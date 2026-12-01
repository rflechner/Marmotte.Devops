using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Marmotte.Devops.DotnetCli;

/// <summary>Starts ASP.NET Core applications for the lifetime of a build or integration test.</summary>
public static partial class AspNetCore
{
    /// <summary>The mechanism used to discover Kestrel's actual listening addresses.</summary>
    public enum EndpointDiscoveryMode
    {
        /// <summary>Read the standard Microsoft.Hosting.Lifetime console messages, without changing the app.</summary>
        HostingLogs,
        /// <summary>Read a JSON array of addresses published by the app after it starts.</summary>
        AddressFile,
    }

    /// <summary>
    /// Environment variable containing the unique address file path in AddressFile mode.
    /// The app must atomically publish a JSON array of IServerAddressesFeature addresses to this path after startup.
    /// </summary>
    public const string AddressFileEnvironmentVariable = "MARMOTTE_ASPNETCORE_ENDPOINTS_FILE";

    /// <summary>Options for starting a Kestrel project with dotnet run.</summary>
    public sealed record StartOptions
    {
        /// <summary>The default options: a dynamic HTTPS endpoint named Https, discovered through hosting logs.</summary>
        public static StartOptions Default { get; } = new();

        /// <summary>The ASP.NET Core project to run.</summary>
        public PathInfo? Project { get; init; }

        /// <summary>The launch profile to use from launchSettings.json.</summary>
        public string? LaunchProfile { get; init; }

        /// <summary>The build configuration.</summary>
        public string? Configuration { get; init; }

        /// <summary>The target framework, when the project targets multiple frameworks.</summary>
        public string? Framework { get; init; }

        /// <summary>Use an already-built project.</summary>
        public bool NoBuild { get; init; }

        /// <summary>Do not restore the project before running.</summary>
        public bool NoRestore { get; init; }

        /// <summary>Arguments passed to the application after --.</summary>
        public IReadOnlyList<string> ApplicationArguments { get; init; } = [];

        /// <summary>Environment variables passed to this application only.</summary>
        public ImmutableDictionary<string, string> Environment { get; init; } = ImmutableDictionary<string, string>.Empty;

        /// <summary>Let Kestrel bind the selected endpoints to OS-assigned loopback ports.</summary>
        public bool DynamicPorts { get; init; } = true;

        /// <summary>
        /// The HTTPS endpoint key under Kestrel:Endpoints. Defaults to Https.
        /// Set to null for HTTP-only applications so startup does not wait for an HTTPS address.
        /// </summary>
        public string? HttpsEndpointName { get; init; } = "Https";

        /// <summary>
        /// The HTTP endpoint key under Kestrel:Endpoints, such as WebApiHttp, or null to disable HTTP discovery.
        /// For HTTP-only applications, also set HttpsEndpointName to null; selecting HTTP does not disable HTTPS.
        /// </summary>
        public string? HttpEndpointName { get; init; }

        /// <summary>How to discover the listening addresses. AddressFile requires explicit app cooperation.</summary>
        public EndpointDiscoveryMode EndpointDiscovery { get; init; } = EndpointDiscoveryMode.HostingLogs;

        /// <summary>Maximum time to build, start and discover the listening addresses.</summary>
        public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromMinutes(2);
    }

    /// <summary>
    /// Starts a project and waits for the selected listening addresses.
    /// Dispose the returned session to stop dotnet run and its child processes.
    /// </summary>
    /// <remarks>
    /// Dynamic ports use 127.0.0.1:0, not a preselected free port. Configure every fixed Kestrel
    /// endpoint that must be isolated. One address per selected protocol is supported.
    /// HTTPS requires a suitable certificate. AddressFile mode does not depend on logging.
    /// </remarks>
    public static async Task<AspNetCoreSession> Start(
        Func<StartOptions, StartOptions>? configure = null,
        PathInfo? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var options = configure is null ? StartOptions.Default : configure(StartOptions.Default);
        ArgumentNullException.ThrowIfNull(options.Project);
        ValidateOptions(options);

        var announced = new ConcurrentDictionary<string, Uri>();
        DirectoryInfo? directory = null;
        CancellationTokenSource? lifetime = null;
        Task<Shell.ShellExecuteResult>? completion = null;
        var handedOff = false;

        try
        {
            directory = options.EndpointDiscovery == EndpointDiscoveryMode.AddressFile
                ? Directory.CreateTempSubdirectory("marmotte-aspnetcore-") : null;
            var addressFile = directory is null ? null : Path.Combine(directory.FullName, "addresses.json");
            var run = CreateRunOptions(options, addressFile);
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(options.StartupTimeout);
            completion = Shell.ExecuteObserved("dotnet", ["run", .. run.ToArguments()], Observe,
                workingDirectory, lifetime.Token);

            try
            {
                while (true)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    if (completion.IsCompleted)
                        await ThrowExitedAsync(completion);

                    if (addressFile is not null && File.Exists(addressFile))
                    {
                        var json = await File.ReadAllTextAsync(addressFile, deadline.Token);
                        var addresses = JsonSerializer.Deserialize(json, AddressFileJsonContext.Default.StringArray)
                            ?? throw new InvalidDataException("The ASP.NET Core address file must contain a JSON array.");
                        var selected = SelectPublishedAddresses(options, addresses);
                        deadline.Token.ThrowIfCancellationRequested();
                        if (completion.IsCompleted)
                            await ThrowExitedAsync(completion);
                        // Remove the handshake directory before handing ownership of the process to the caller.
                        directory!.Delete(recursive: true);
                        directory = null;
                        var session = new AspNetCoreSession(selected.Https, selected.Http, lifetime, completion);
                        handedOff = true;
                        return session;
                    }

                    if (addressFile is null
                        && (options.HttpsEndpointName is null || announced.ContainsKey("https"))
                        && (options.HttpEndpointName is null || announced.ContainsKey("http")))
                    {
                        var session = new AspNetCoreSession(
                            options.HttpsEndpointName is null ? null : announced["https"],
                            options.HttpEndpointName is null ? null : announced["http"], lifetime, completion);
                        handedOff = true;
                        return session;
                    }

                    await Task.WhenAny(Task.Delay(100, deadline.Token), completion).WaitAsync(deadline.Token);
                }
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"ASP.NET Core did not publish its listening addresses within {options.StartupTimeout} ({options.EndpointDiscovery}).", ex);
            }
        }
        finally
        {
            try
            {
                if (!handedOff && lifetime is not null)
                {
                    if (completion is not null)
                        await AspNetCoreSession.StopAsync(lifetime, completion);
                    else
                        lifetime.Dispose();
                }
            }
            finally
            {
                if (directory is not null && Directory.Exists(directory.FullName))
                    directory.Delete(recursive: true);
            }
        }

        void Observe(string line)
        {
            if (options.EndpointDiscovery == EndpointDiscoveryMode.HostingLogs
                && TryParseListeningAddress(line, out var address) && address is not null
                && (!options.DynamicPorts || address.Host == "127.0.0.1"))
                announced.TryAdd(address.Scheme, address);
        }
    }

    private static void ValidateOptions(StartOptions options)
    {
        if (options.HttpsEndpointName is null && options.HttpEndpointName is null)
            throw new ArgumentException("At least one Kestrel endpoint must be selected.", nameof(options));
        foreach (var name in new[] { options.HttpsEndpointName, options.HttpEndpointName })
        {
            if (name is not null && (string.IsNullOrWhiteSpace(name) || name.Contains(':') || name.Contains("__")))
                throw new ArgumentException("Endpoint names must be non-empty Kestrel configuration keys.", nameof(options));
        }

        if (options.HttpsEndpointName is not null && options.HttpsEndpointName.Equals(options.HttpEndpointName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("HTTP and HTTPS must have distinct endpoint names.", nameof(options));
        if (!Enum.IsDefined(options.EndpointDiscovery))
            throw new ArgumentOutOfRangeException(nameof(options), "Unknown endpoint discovery mode.");
        if (options.StartupTimeout <= TimeSpan.Zero || options.StartupTimeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(options), "StartupTimeout must be a positive, finite timer duration.");
    }

    internal static Dotnet.RunOptions CreateRunOptions(StartOptions options, string? addressFile = null)
    {
        // dotnet run --environment takes precedence over launch profile variables and inherited
        // environment variables. Do not edit the application's configuration or the parent process.
        var environment = options.Environment.WithComparers(StringComparer.OrdinalIgnoreCase)
            .SetItem(AddressFileEnvironmentVariable, addressFile ?? string.Empty);

        if (options.EndpointDiscovery == EndpointDiscoveryMode.HostingLogs)
        {
            environment = environment
                .SetItem("Logging__LogLevel__Microsoft.Hosting.Lifetime", "Information")
                .SetItem("Logging__Console__LogLevel__Microsoft.Hosting.Lifetime", "Information")
                .SetItem("Logging__Console__FormatterName", "simple")
                .SetItem("Logging__Console__FormatterOptions__SingleLine", "false")
                .SetItem("Logging__Console__FormatterOptions__ColorBehavior", "Disabled");
        }

        if (options.DynamicPorts)
        {
            if (options.HttpsEndpointName is { } https)
                environment = environment.SetItem($"Kestrel__Endpoints__{https}__Url", "https://127.0.0.1:0");
            if (options.HttpEndpointName is { } http)
                environment = environment.SetItem($"Kestrel__Endpoints__{http}__Url", "http://127.0.0.1:0");
        }

        return Dotnet.RunOptions.Default with
        {
            Project = options.Project,
            LaunchProfile = options.LaunchProfile,
            Configuration = options.Configuration,
            Framework = options.Framework,
            NoBuild = options.NoBuild,
            NoRestore = options.NoRestore,
            ApplicationArguments = options.ApplicationArguments,
            Environment = environment,
        };
    }

    internal static (Uri? Https, Uri? Http) SelectPublishedAddresses(StartOptions options, IEnumerable<string> values)
    {
        var addresses = values.Select(value => ParseAddress(value)
            ?? throw new InvalidDataException($"Invalid ASP.NET Core listening address: {value}.")).ToArray();

        return (Select("https", options.HttpsEndpointName), Select("http", options.HttpEndpointName));

        Uri? Select(string scheme, string? endpoint)
        {
            if (endpoint is null)
                return null;
            var matches = addresses.Where(address => address.Scheme == scheme).Distinct().ToArray();
            if (matches.Length != 1 || (options.DynamicPorts && matches[0].Host != "127.0.0.1"))
                throw new InvalidDataException($"Expected one {scheme} listening address for endpoint '{endpoint}'.");
            return matches[0];
        }
    }

    internal static bool TryParseListeningAddress(string line, out Uri? address)
    {
        const string prefix = "Now listening on: ";
        line = line.Trim();
        address = line.StartsWith(prefix, StringComparison.Ordinal) ? ParseAddress(line[prefix.Length..].Trim()) : null;
        return address is not null;
    }

    private static Uri? ParseAddress(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var candidate)
            && candidate.Scheme is ("http" or "https")
            && candidate.Port > 0
            && candidate.AbsolutePath == "/"
            && candidate.Query.Length == 0
            && candidate.Fragment.Length == 0
            && candidate.UserInfo.Length == 0
            ? candidate : null;

    internal static async Task ThrowExitedAsync(Task<Shell.ShellExecuteResult> completion)
    {
        var result = await completion;
        Shell.ThrowIfNotFailed(result);
        throw new InvalidOperationException("The ASP.NET Core process exited unexpectedly.");
    }

    // Source-generated so AddressFile mode also works in file-based apps, where
    // reflection-based serialization is disabled by default.
    [JsonSerializable(typeof(string[]))]
    private sealed partial class AddressFileJsonContext : JsonSerializerContext
    {
    }
}

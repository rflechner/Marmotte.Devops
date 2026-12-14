using System.Net;
using Marmotte.Devops.DotnetCli;
using Xunit;

namespace Marmotte.Devops.Build.Tests;

public sealed class AspNetCoreTests
{
    [Fact]
    public void Dynamic_ports_override_only_selected_endpoints_and_preserve_environment()
    {
        var options = AspNetCore.StartOptions.Default with
        {
            Project = "api.csproj",
            LaunchProfile = "Integration",
            HttpsEndpointName = "Secure",
            HttpEndpointName = "Plain",
            Environment = AspNetCore.StartOptions.Default.Environment
                .SetItem("KESTREL__ENDPOINTS__SECURE__URL", "https://localhost:5001")
                .SetItem("Sample__Value", "hello")
        };

        var run = AspNetCore.CreateRunOptions(options);
        Assert.Equal("https://127.0.0.1:0", run.Environment["Kestrel__Endpoints__Secure__Url"]);
        Assert.Equal("http://127.0.0.1:0", run.Environment["Kestrel__Endpoints__Plain__Url"]);
        Assert.Equal("hello", run.Environment["Sample__Value"]);
        Assert.Equal("Integration", run.LaunchProfile);
        Assert.Equal("api.csproj", run.Project!.Value);
        Assert.Contains("Kestrel__Endpoints__Secure__Url=https://127.0.0.1:0",
            run.ToArguments(), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("https://localhost:5001", options.Environment["KESTREL__ENDPOINTS__SECURE__URL"]);
    }

    [Fact]
    public void Fixed_ports_are_preserved()
    {
        var options = AspNetCore.StartOptions.Default with
        {
            DynamicPorts = false,
            Environment = AspNetCore.StartOptions.Default.Environment
                .SetItem("Kestrel__Endpoints__Https__Url", "https://localhost:5001")
        };

        Assert.Equal("https://localhost:5001",
            AspNetCore.CreateRunOptions(options).Environment["Kestrel__Endpoints__Https__Url"]);
    }

    [Fact]
    public void Address_file_mode_does_not_change_logging_configuration()
    {
        var options = AspNetCore.StartOptions.Default with
        {
            EndpointDiscovery = AspNetCore.EndpointDiscoveryMode.AddressFile,
            Environment = AspNetCore.StartOptions.Default.Environment
                .SetItem("Logging__LogLevel__Microsoft.Hosting.Lifetime", "None")
        };
        var run = AspNetCore.CreateRunOptions(options, "/example/addresses.json");
        Assert.Equal("/example/addresses.json", run.Environment[AspNetCore.AddressFileEnvironmentVariable]);
        Assert.Equal("None", run.Environment["Logging__LogLevel__Microsoft.Hosting.Lifetime"]);
        Assert.False(run.Environment.ContainsKey("Logging__Console__FormatterName"));
    }

    [Theory]
    [InlineData("      Now listening on: https://127.0.0.1:54321", true)]
    [InlineData("Now listening on: http://127.0.0.1:12345", true)]
    [InlineData("Now listening on: http://127.0.0.1:0", false)]
    [InlineData("Now listening on: ftp://localhost:12345", false)]
    [InlineData("Now listening on: http://127.0.0.1:12345/path", false)]
    [InlineData("Application started", false)]
    public void Hosting_log_parser_accepts_only_bound_http_addresses(string line, bool expected)
    {
        Assert.Equal(expected, AspNetCore.TryParseListeningAddress(line, out var address));
        Assert.Equal(expected, address is not null);
    }

    [Fact]
    public void Published_addresses_are_selected_by_protocol()
    {
        var options = AspNetCore.StartOptions.Default with { HttpEndpointName = "Http" };
        var result = AspNetCore.SelectPublishedAddresses(options,
            ["http://127.0.0.1:54000", "https://127.0.0.1:54001"]);

        Assert.Equal(54001, result.Https!.Port);
        Assert.Equal(54000, result.Http!.Port);
    }

    [Fact]
    public void Http_only_mode_has_no_https_address()
    {
        var options = AspNetCore.StartOptions.Default with { HttpsEndpointName = null, HttpEndpointName = "Http" };
        var result = AspNetCore.SelectPublishedAddresses(options, ["http://127.0.0.1:54321"]);
        Assert.Null(result.Https);
        Assert.Equal(54321, result.Http!.Port);
    }

    [Theory]
    [InlineData(AspNetCore.EndpointDiscoveryMode.HostingLogs)]
    [InlineData(AspNetCore.EndpointDiscoveryMode.AddressFile)]
    public async Task Start_discovers_a_custom_http_endpoint_without_waiting_for_https(
        AspNetCore.EndpointDiscoveryMode discovery)
    {
        var directory = Directory.CreateTempSubdirectory("marmotte-http-endpoint-");
        var ct = TestContext.Current.CancellationToken;
        try
        {
            var project = Path.Combine(directory.FullName, "Api.csproj");
            await File.WriteAllTextAsync(project, """
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <RestoreSources>$(MSBuildThisFileDirectory)</RestoreSources>
                  </PropertyGroup>
                </Project>
                """, ct);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "appsettings.json"), """
                {
                  "Kestrel": {
                    "Endpoints": {
                      "WebApiHttp": { "Url": "http://127.0.0.1:5000" }
                    }
                  },
                  "Logging": { "LogLevel": { "Default": "Warning" } }
                }
                """, ct);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "Program.cs"), """
                using System.Text.Json;
                using Microsoft.AspNetCore.Hosting.Server;
                using Microsoft.AspNetCore.Hosting.Server.Features;

                var builder = WebApplication.CreateBuilder(args);
                await using var app = builder.Build();
                app.MapGet("/health", () => Results.Ok());
                app.MapGet("/configured-endpoint", () => app.Configuration["Kestrel:Endpoints:WebApiHttp:Url"]!);
                await app.StartAsync();

                if (Environment.GetEnvironmentVariable("MARMOTTE_ASPNETCORE_ENDPOINTS_FILE") is { Length: > 0 } path)
                {
                    var addresses = app.Services.GetRequiredService<IServer>()
                        .Features.Get<IServerAddressesFeature>()!.Addresses;
                    await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(addresses.ToArray()));
                    File.Move(path + ".tmp", path);
                }

                await app.WaitForShutdownAsync();
                """, ct);

            await using var session = await AspNetCore.Start(o => o with
            {
                Project = project,
                HttpsEndpointName = null,
                HttpEndpointName = "WebApiHttp",
                EndpointDiscovery = discovery
            }, workingDirectory: directory.FullName, cancellationToken: ct);

            Assert.Null(session.HttpsUrl);
            Assert.NotNull(session.HttpUrl);
            Assert.Equal(session.HttpUrl, session.BaseUrl);
            var address = new Uri(session.BaseUrl);
            Assert.Equal("http", address.Scheme);
            Assert.Equal("127.0.0.1", address.Host);
            Assert.InRange(address.Port, 1, 65535);
            await session.WaitForHealthCheck(cancellationToken: ct);

            using var client = new HttpClient();
            Assert.Equal("http://127.0.0.1:0",
                await client.GetStringAsync(new Uri(address, "/configured-endpoint"), ct));
        }
        finally
        {
            // On Windows the child API can still hold its executable briefly after dotnet run exits.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    directory.Delete(recursive: true);
                    break;
                }
                catch (Exception ex) when (OperatingSystem.IsWindows() && attempt < 10 &&
                    ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(100, CancellationToken.None);
                }
            }
        }
    }

    [Theory]
    [InlineData("https://127.0.0.1:0")]
    [InlineData("https://localhost:54321")]
    [InlineData("http://127.0.0.1:54321")]
    [InlineData("not an address")]
    public void Missing_or_invalid_published_https_address_is_rejected(string value)
    {
        Assert.Throws<InvalidDataException>(() =>
            AspNetCore.SelectPublishedAddresses(AspNetCore.StartOptions.Default, [value]));
    }

    [Fact]
    public void Ambiguous_published_addresses_are_rejected()
    {
        Assert.Throws<InvalidDataException>(() =>
            AspNetCore.SelectPublishedAddresses(AspNetCore.StartOptions.Default,
                ["https://127.0.0.1:54321", "https://127.0.0.1:54322"]));
    }

    [Fact]
    public async Task Already_canceled_start_does_not_launch_a_process()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AspNetCore.Start(o => o with { Project = "missing.csproj" },
                cancellationToken: new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task Start_failure_is_reported_without_waiting_for_the_deadline()
    {
        PathInfo missing = Path.Combine(Path.GetTempPath(), "marmotte-" + Guid.NewGuid().ToString("N"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AspNetCore.Start(o => o with
            {
                Project = missing / "missing.csproj",
                EndpointDiscovery = AspNetCore.EndpointDiscoveryMode.AddressFile,
                StartupTimeout = TimeSpan.FromSeconds(30)
            }, workingDirectory: missing, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Dispose_cancels_the_owned_process_and_is_idempotent()
    {
        var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        var completion = WaitForCancellationAsync(token);
        var session = new AspNetCoreSession(new Uri("https://127.0.0.1:54321"), null, lifetime, completion);

        await Task.WhenAll(session.DisposeAsync().AsTask(), session.DisposeAsync().AsTask());

        Assert.True(token.IsCancellationRequested);
        Assert.True(completion.IsCanceled);
    }

    [Fact]
    public async Task Health_check_retries_until_success()
    {
        var lifetime = new CancellationTokenSource();
        var completion = WaitForCancellationAsync(lifetime.Token);
        await using var session = new AspNetCoreSession(null, new Uri("http://127.0.0.1:54321"), lifetime, completion);
        using var handler = new HealthHandler();
        using var client = new HttpClient(handler);

        await session.WaitForHealthCheck("/health", httpClient: client,
            timeout: TimeSpan.FromSeconds(5), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.Requests);
        Assert.Equal(new Uri("http://127.0.0.1:54321/health"), handler.LastAddress);
    }

    [Fact]
    public async Task Health_check_detects_a_process_that_has_exited()
    {
        var lifetime = new CancellationTokenSource();
        var completion = Task.FromResult<Shell.ShellExecuteResult>(new Shell.ShellExecuteSuccess(0, "", ""));
        await using var session = new AspNetCoreSession(null, new Uri("http://127.0.0.1:54321"), lifetime, completion);
        using var client = new HttpClient(new HealthHandler());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.WaitForHealthCheck(httpClient: client, cancellationToken: TestContext.Current.CancellationToken));
    }

    private static async Task<Shell.ShellExecuteResult> WaitForCancellationAsync(CancellationToken token)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
        throw new InvalidOperationException("The delay should have been canceled.");
    }

    private sealed class HealthHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public Uri? LastAddress { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastAddress = request.RequestUri;
            Requests++;
            return Task.FromResult(new HttpResponseMessage(Requests == 1
                ? HttpStatusCode.ServiceUnavailable
                : HttpStatusCode.OK));
        }
    }
}

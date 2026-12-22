#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:project ../../src/Marmotte.Deploy.Windows/Marmotte.Deploy.Windows.csproj
#:include devops/Ps.WindowsServices.g.cs
#:property PublishAot=false

/*
 * Run these commands from samples/PowershellDeployment in PowerShell.
 * Publish the worker first with 'dotnet run --file build.cs'. Then run
 * 'dotnet run --file deploy.cs' to install, start and check the worker.
 * To stop and remove the service while keeping the published files, run
 * 'dotnet run --file deploy.cs -- --uninstall'. The aliases are -u and /uninstall.
 *
 * Managing the service normally requires administrator rights. To request
 * UAC elevation for this deployment only, run the following command.
 *   Start-Process dotnet -Verb RunAs -ArgumentList 'run --file deploy.cs' -WorkingDirectory $PWD.Path -Wait
 *
 * Alternatively, open an elevated PowerShell 7 window in this directory.
 *   Start-Process pwsh -Verb RunAs -WorkingDirectory $PWD.Path
 * In the new window, run 'dotnet run --file deploy.cs'.
 *
 * Windows 11 24H2 and later also support sudo. Enable it in Windows developer
 * settings if needed. The default mode opens a new window. Inline mode runs
 * the command in the current terminal.
 *   sudo dotnet run --file deploy.cs
 *
 * If the service is already running, a regular terminal is enough to check /health.
 * This local sample uses LocalSystem. Protect the publish directory from untrusted writes.
 */

using System.Security.Principal;
using System.Text.Json;
using Marmotte.Deploy.Windows;
using Marmotte.Devops;
using Marmotte.Devops.Deploy;
using Spectre.Console;

var options = Args.ParseCommandLineArgs(args, allowSlashOptions: true);

var wait = options.GetBoolOrDefault("--wait", defaultValue: false);
var uninstall = options.GetBoolOrDefault(["--uninstall", "-u", "/uninstall"], defaultValue: false);

// Only a single bare switch may remove the service.
// var uninstall = args.Length == 1 && options.ContainsKey(args[0]) &&
//                 options.GetBool("--uninstall", "-u", "/uninstall");
// if (args.Length != 0 && !uninstall)
// {
//     Console.Error.WriteLine("Usage: dotnet run --file deploy.cs -- [--uninstall | -u | /uninstall]");
//     return 2;
// }

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This proof of concept requires Windows.");
    return 1;
}

Banner.Show();

const string serviceName = "MarmotteWorker";
var sampleDir = Runtime.GetScriptDirectory();
PathInfo solutionDir = Path.GetFullPath(sampleDir / ".." / "..");
var appDir = solutionDir / "artifacts" / "marmotte-worker";

try
{
    using var session = RemoteSession.Local();
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var ct = deadline.Token;

    // -Include returns no rows when the service is absent. -Name would raise an error.
    var query = from service in Ps.WindowsServices.GetService(include: [serviceName])
                select service.Status;

    async Task<string?> ReadStatusAsync()
    {
        while (true)
        {
            var state = (await session.Run(query, ct)).SingleOrDefault();
            if (state is null || !state.EndsWith("Pending", StringComparison.Ordinal)) return state;
            await Task.Delay(500, ct);
        }
    }

    var status = await ReadStatusAsync();
    if (uninstall && status is null)
    {
        AnsiConsole.WriteLine($"{serviceName} is already uninstalled.");
        return Exit(0, wait);
    }

    if (uninstall)
    {
        if (status != "Stopped")
        {
            AnsiConsole.WriteLine($"Stopping {serviceName} ...");
            await Ps.WindowsServices.StopService([serviceName], confirm: false).Invoke(session, ct);
            status = await ReadStatusAsync();
            if (status is not (null or "Stopped"))
                throw new InvalidOperationException($"{serviceName} is still {status}.");
        }

        if (status is not null)
        {
            await Ps.WindowsServices.RemoveService(serviceName, confirm: false).Invoke(session, ct);
            while (await ReadStatusAsync() is not null)
                await Task.Delay(500, ct);
        }
        AnsiConsole.WriteLine($"{serviceName} uninstalled.");
        return Exit(0, wait);
    }

    if (status is null)
    {
        AnsiConsole.MarkupLine("MarmotteWorker is not installed.");
        var executable = appDir / "MarmotteWorker.exe";
        if (!executable.IsFile)
        {
            Console.Error.WriteLine($"Missing {executable}. Run 'dotnet run --file build.cs' first.");
            return Exit(1, wait);
        }

        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        {
            Console.Error.WriteLine("To install MarmotteWorker, open a terminal as administrator and run 'dotnet run --file deploy.cs' again.");

            return Exit(1, wait);
        }

        AnsiConsole.MarkupLine("Installing ...");
        await Ps.WindowsServices.NewService(
            serviceName,
            binaryPathName: $"\"{executable}\"",
            displayName: "Marmotte Worker sample",
            startupType: Ps.WindowsServices.NewServiceStartupType.AutomaticDelayedStart).Invoke(session, ct);
        AnsiConsole.MarkupLine("Installed.");
        status = await ReadStatusAsync();
    }

    if (status == "Stopped")
    {
        AnsiConsole.WriteLine($"Starting {serviceName} ...");
        await Ps.WindowsServices.StartService([serviceName]).Invoke(session, ct);
        status = await ReadStatusAsync();
    }
    if (status != "Running")
        throw new InvalidOperationException($"{serviceName} is {status ?? "missing"}.");

    AnsiConsole.WriteLine($"{serviceName} is running.");
    using var settings = JsonDocument.Parse(File.ReadAllText(appDir / "appsettings.json"));
    if (!settings.RootElement.TryGetProperty("Urls", out var urls) ||
        !Uri.TryCreate(urls.GetString(), UriKind.Absolute, out var address) ||
        address.Scheme is not ("http" or "https"))
        throw new InvalidDataException("Expected an HTTP or HTTPS address in appsettings.json under Urls.");
    var health = new Uri(address, "/health");
    await WaitForHealthAsync(health, ct);
    AnsiConsole.WriteLine($"{health} returned Healthy.");

    return Exit(0, wait);
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine($"Timed out after 30 seconds waiting for {serviceName}.");
    return Exit(1, wait);
}
catch (Exception error)
{
    Console.Error.WriteLine($"{serviceName} operation failed. {error.Message}");
    return Exit(1, wait);
}

static int Exit(int code, bool shouldWait)
{
    if (shouldWait)
    {
        AnsiConsole.MarkupLine("Press any key to exit.");
        Console.ReadKey(true);
    }

    return code;
}

static async Task WaitForHealthAsync(Uri health, CancellationToken ct)
{
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(2)
    };
    var lastFailure = "No response";
    try
    {
        while (true)
        {
            try
            {
                using var response = await client.GetAsync(health, ct);
                var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
                if (response.IsSuccessStatusCode && body == "Healthy") return;
                lastFailure = $"HTTP {(int)response.StatusCode} with body '{body}'";
            }
            catch (HttpRequestException error)
            {
                lastFailure = error.Message;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lastFailure = "Request timed out";
            }

            await Task.Delay(500, ct);
        }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        throw new TimeoutException($"Health check {health} timed out. {lastFailure}.");
    }
}

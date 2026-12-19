#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:project src/Marmotte.Deploy.Windows/Marmotte.Deploy.Windows.csproj
#:project src/Marmotte.Deploy.Unix/Marmotte.Deploy.Unix.csproj
#:property PublishAot=false

using System.Management.Automation;
using System.Security;
using Marmotte.Deploy.Unix;
using Marmotte.Deploy.Windows;
using Marmotte.Devops.Deploy;

if (args is not ([] or ["--show-plan"] or ["--apply", _, _] or ["--apply", _, _, "--ssh"]))
{
    Console.Error.WriteLine("Usage: deploy-service.cs [--show-plan | --apply HOST ZIP [--ssh]]");
    return 2;
}

var package = new ServicePackage("MarmotteWorker", @"C:\Apps\MarmotteWorker",
    "MarmotteWorker.exe", args.Length >= 3 ? args[2] : "publish.zip");

Remote<string> ProgramSteps() =>
    from host in ComputerName()
    from service in WindowsService.Install(package, () => Credential("SERVICE"),
        () => new Dictionary<string, string> { ["Deployment:Environment"] = Required("DEPLOY_ENVIRONMENT") })
    select $"{service} is running on {host}";

if (args.Length < 3)
{
    Console.WriteLine(Deploy.ShowPlan(ProgramSteps));
    return 0;
}

async Task<IRemoteSession> ConnectAsync()
{
    if (args.Length == 4) return await Ssh.Open(null, args[1]);
    if (!OperatingSystem.IsWindows())
        throw new PlatformNotSupportedException("WinRM requires Windows. Use --ssh for an OpenSSH connection.");

    return Environment.GetEnvironmentVariable("WINRM_USER") is null
        ? RemoteSession.Connect(args[1], useSsl: true)
        : RemoteSession.Connect(args[1], Credential("WINRM"));
}

try
{
    Console.WriteLine(await Deploy.Run(ConnectAsync, ProgramSteps));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

// Custom DSL helpers are ordinary functions. Keep all I/O inside the delegate.
static Remote<string> ComputerName() => Remote.Step("Read the target computer name", "<host>",
    (session, token) => session.TestConnection(token));

static string Required(string key) =>
    Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
        ? value : throw new InvalidOperationException($"Set {key} in the pipeline.");

static PSCredential Credential(string prefix)
{
    var password = new SecureString();
    foreach (var c in Required(prefix + "_PASSWORD")) password.AppendChar(c);
    password.MakeReadOnly();
    return new PSCredential(Required(prefix + "_USER"), password);
}

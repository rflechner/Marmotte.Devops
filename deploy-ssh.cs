#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:property PublishAot=false
#:project "src/Marmotte.Deploy.Unix/Marmotte.Deploy.Unix.csproj"

// SSH deployment smoke test. Uses the OpenSSH client (ssh, sftp, scp) shipped with
// Windows 10/11, Windows Server 2019+, Linux and macOS: no extra NuGet package.

using Marmotte.Deploy.Unix;
using Marmotte.Devops;
using Marmotte.Devops.Deploy;
using Spectre.Console;

AnsiConsole.Write(new FigletText("Marmotte Deploy"));

var identity = Args.CommandLineArgs.GetStringOrDefault(["--identity", "-i"], string.Empty);
var port = Args.CommandLineArgs.GetIntOrDefault(["--port", "-p"], 22);
var hostname = Args.CommandLineArgs.GetString("--hostname");

// Expand ~ ourselves: not every shell does it for arguments of native commands.
if (identity is ['~', '/' or '\\', ..])
    identity = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), identity[2..]);

if (!string.IsNullOrWhiteSpace(identity) && !File.Exists(identity))
{
    Console.Error.WriteLine($"Private key not found: {identity}");
    return 1;
}

using IRemoteSession session = new SshSession(new SshOptions(null, hostname, port,
    string.IsNullOrWhiteSpace(identity) ? null : identity));
var output = await session.TestConnection();

AnsiConsole.MarkupLine("[tan]Connection test result:[/]");
AnsiConsole.WriteLine(output);

var id = Guid.NewGuid().ToString("N");
var payload = $"Hello from Marmotte Build! {id}";

PathInfo localDirectory = Directory.CreateTempSubdirectory("marmotte-deploy-").FullName;
try
{
    File.WriteAllText(localDirectory / $"upload-{id}.txt", payload);
    AnsiConsole.MarkupLine("[tan]Uploading to ~/marmotte-tests[/]");
    (await session.Upload(localDirectory, "marmotte-tests")).ThrowIfNotFailed();
}
finally { Directory.Delete(localDirectory, recursive: true); }

return 0;

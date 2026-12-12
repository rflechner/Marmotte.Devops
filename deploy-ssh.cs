#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:property PublishAot=false
#:project "src/Marmotte.Devops/Marmotte.Devops.csproj"
#:project "src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj"
#:project "src/Marmotte.Devops.Deploy/Marmotte.Devops.Deploy.csproj"

// SSH deployment smoke test. Uses the OpenSSH client (ssh, scp) shipped with
// Windows 10/11, Windows Server 2019+, Linux and macOS: no extra NuGet package.

using Marmotte.Devops;
using Marmotte.Devops.Build;
using Marmotte.Devops.Deploy;
using Spectre.Console;
using static Marmotte.Devops.Shell;

AnsiConsole.Write(new FigletText("Marmotte Deploy"));

var identity = Args.CommandLineArgs.GetStringOrDefault(["--identity", "-i"], string.Empty);
var port = Args.CommandLineArgs.GetIntOrDefault(["--port", "-p"], 22);
var hostname = Args.CommandLineArgs.GetString("--hostname");

if (!string.IsNullOrWhiteSpace(identity) && !File.Exists(identity))
{
    Console.Error.WriteLine($"Private key not found: {identity}");
    return 1;
}

// Expand ~ ourselves: not every shell does it for arguments of native commands.
if (identity is ['~', '/' or '\\', ..])
    identity = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), identity[2..]);

var session = await Ssh.Open(string.Empty, hostname);
var output = await session.TestConnection();

AnsiConsole.MarkupLine("[tan]Connection test result:[/]");
AnsiConsole.WriteLine(output);


var id = Guid.NewGuid().ToString("N");
var payload = $"Hello from Marmotte Build! {id}";

PathInfo localDirectory = Directory.CreateTempSubdirectory("marmotte-deploy-").FullName;
var localUploadedFile = localDirectory / "upload.txt";
File.WriteAllText(localUploadedFile, payload);

var sourceFolder = localDirectory / "/**";

AnsiConsole.MarkupLine($"[tan]Uploading folder {sourceFolder} to remote host:[/]");

await session.Upload(sourceFolder, "d:\\marmotte-tests");

return 0;
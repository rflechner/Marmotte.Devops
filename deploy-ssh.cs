#!/usr/bin/env dotnet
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
var remoteFile = $"marmotte-deploy-{id}.txt"; // Relative: resolved in the remote user's home directory.
var payload = $"Hello from Marmotte Build! {id}";

PathInfo localDirectory = Directory.CreateTempSubdirectory("marmotte-deploy-").FullName;
var localUploadedFile = localDirectory / "upload.txt";
File.WriteAllText(localUploadedFile, payload);

var sourceFolder = localDirectory / "/**";

AnsiConsole.MarkupLine($"[tan]Uploading folder {sourceFolder} to remote host:[/]");

await session.Upload(sourceFolder, "d:\\marmotte-tests");

// // BatchMode: never prompt (fail instead), so a missing key or an unknown host key
// // is reported as an error rather than blocking an unattended deployment.
// string[] options = ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15"];
//
// // IdentitiesOnly: offer only this key, not every key loaded in ssh-agent.
// if (identity is not null)
//     options = [.. options, "-i", Path.GetFullPath(identity), "-o", "IdentitiesOnly=yes"];
//
// string[] sshOptions = port is null ? options : [.. options, "-p", port];
// string[] scpOptions = port is null ? options : [.. options, "-P", port];
//
// // scp would read "C:\..." as a host named "C", so local files are passed as
// // names relative to a working directory instead of absolute paths.
// var localDirectory = Directory.CreateTempSubdirectory("marmotte-deploy-");
//
// await Ssh.Open(string.Empty, "localhost", identity: "");
//
// try
// {
//     // Use a unique name so an existing remote file is never overwritten.
//     var id = Guid.NewGuid().ToString("N");
//     var remoteFile = $"marmotte-deploy-{id}.txt"; // Relative: resolved in the remote user's home directory.
//     var payload = $"Hello from Marmotte Build! {id}";
//
//     File.WriteAllText(Path.Combine(localDirectory.FullName, "upload.txt"), payload);
//
//     Step("Remote computer name", await Execute("ssh", [.. sshOptions, destination, "hostname"], null));
//     Step("Upload", await Execute("scp", [.. scpOptions, "upload.txt", $"{destination}:{remoteFile}"], localDirectory.FullName));
//     Step("Download", await Execute("scp", [.. scpOptions, $"{destination}:{remoteFile}", "download.txt"], localDirectory.FullName));
//
//     var actual = File.ReadAllText(Path.Combine(localDirectory.FullName, "download.txt"));
//     if (!string.Equals(payload, actual, StringComparison.Ordinal))
//         throw new InvalidOperationException("Remote file content did not match the original payload.");
//
//     Console.WriteLine($"Remote file: ~/{remoteFile}");
//     Console.WriteLine("Remote write/read verification succeeded.");
//     return 0;
// }
// catch (Exception ex)
// {
//     Console.Error.WriteLine($"SSH deployment failed: {ex.Message}");
//     return 1;
// }
// finally
// {
//     localDirectory.Delete(recursive: true);
// }
//
// static void Step(string name, ShellExecuteResult result)
// {
//     // ssh and scp exit with 255 when the connection or authentication fails.
//     if (result is ShellExecuteFailure { ExitCode: 255 })
//         throw new InvalidOperationException(
//             $"{name}: SSH connection or authentication failed. Check that sshd runs on the target, " +
//             "that your public key is authorized there, that a passphrase-protected key is loaded in " +
//             "ssh-agent (ssh-add), and that the host key is in known_hosts (connect once with ssh to accept it).");
//
//     try
//     {
//         result.ThrowIfNotFailed();
//     }
//     catch (InvalidOperationException ex)
//     {
//         throw new InvalidOperationException($"{name}: {ex.Message}", ex);
//     }
// }
//
// static int Usage()
// {
//     Console.Error.WriteLine("Usage: deploy-ssh.cs <[user@]host> [--port <port>] [--identity <private-key-path>]");
//     return 1;
// }

return 0;
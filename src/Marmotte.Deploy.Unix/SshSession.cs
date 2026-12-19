using System.Text;
using System.Text.Json;
using Marmotte.Devops;
using Marmotte.Devops.Deploy;

namespace Marmotte.Deploy.Unix;

/// <summary>
/// Represents an SSH-based remote session used to test connectivity and execute commands on a remote host.
/// </summary>
/// <param name="options">The SSH connection options, including host, port, user name, and identity file information.</param>
/// <remarks>
/// The session invokes the local SSH client with the configured connection options to communicate with the remote host.
/// Operations are asynchronous and support cancellation through a cancellation token.
/// </remarks>
public class SshSession(SshOptions options) : IRemoteSession
{
    /// <summary>
    /// Tests the SSH connection by executing a remote hostname command and capturing its output.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the connection test operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the output returned by the remote hostname command.</returns>
    public async Task<string> TestConnection(CancellationToken cancellationToken = default)
    {
        var result = await ExecuteRemoteCommand("hostname", cancellationToken);
        return ReadOutput(result).Trim();
    }

    /// <summary>
    /// Executes a command on the remote SSH host and returns the shell execution result.
    /// </summary>
    /// <param name="command">The command to execute on the remote SSH host.</param>
    /// <param name="cancellationToken">A token used to cancel the remote command execution.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the outcome of the remote command execution.</returns>
    public Task<Shell.ShellExecuteResult> ExecuteRemoteCommand(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        return Shell.Execute("ssh", [.. options.ToSshCommandArgs(), command], workingDirectory: null, cancellationToken);
    }

    // Only the fixed bootstrap appears on the command line. Send the script and its parameters
    // through stdin as a single ASCII line, including when a setting contains quotes or newlines.
    private const string PowerShellBootstrap = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        $bytes = [Convert]::FromBase64String([Console]::ReadLine())
        $request = ConvertFrom-Json -InputObject ([Text.Encoding]::UTF8.GetString($bytes))
        $bound = @{}
        if ($request.parameters) {
            foreach ($p in $request.parameters.PSObject.Properties) { $bound[$p.Name] = $p.Value }
        }
        & ([scriptblock]::Create($request.script)) @bound
        """;

    /// <inheritdoc/>
    public async Task<string> InvokePowerShell(string script, IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var (arguments, input) = PowerShellCommand(script, parameters);
        var result = await Shell.ExecuteWithInputAsync("ssh",
            [.. options.ToSshCommandArgs(), .. arguments], input, cancellationToken);
        return ReadOutput(result).TrimEnd('\r', '\n');
    }

    internal static (string[] Arguments, string Input) PowerShellCommand(string script,
        IReadOnlyDictionary<string, string>? parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(PowerShellBootstrap));
        var input = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new { script, parameters }));
        return (["powershell.exe", "-NoProfile", "-NonInteractive", "-OutputFormat", "Text", "-EncodedCommand", encoded], input);
    }

    private static string ReadOutput(Shell.ShellExecuteResult result) => result switch
    {
        Shell.ShellExecuteSuccess success => success.StandardOutput,
        Shell.ShellExecuteFailure failure => throw new InvalidOperationException(
            $"Remote command failed ({failure.ExitCode}): {failure.ErrorOutput.Trim()}"),
        Shell.ShellExecuteNotStarted error => throw new InvalidOperationException(error.Reason)
    };

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// The remote directories are created with <c>sftp</c>, which works the same whatever the shell of the remote
    /// host, Linux or Windows. The files are then copied with <c>scp</c>, one command per remote directory, split when
    /// there are too many files for one command line.
    /// </para>
    /// <para>
    /// <c>scp</c> runs in the local directory of the files, which are passed as relative paths: an absolute Windows
    /// path such as <c>C:\app</c> would be read as a file on a host named <c>C</c>.
    /// </para>
    /// </remarks>
    public async Task<Shell.ShellExecuteResult> Upload(PathInfo source, string remoteDirectory, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plan = ScpUploadPlan.Create(source, remoteDirectory);
        if (plan.Batches.Count == 0)
            return new Shell.ShellExecuteNotStarted("scp", $"No file matches {source}.");

        var created = await CreateRemoteDirectoriesAsync(plan.RemoteDirectories, cancellationToken);
        if (created is not Shell.ShellExecuteSuccess)
            return created;

        var standardOutput = new StringBuilder();
        var errorOutput = new StringBuilder();
        foreach (var batch in plan.Batches)
        {
            var result = await Shell.Execute(
                "scp",
                [.. options.ToScpCommandArgs(), .. batch.LocalFiles, options.ToScpTarget(batch.RemoteDirectory.TrimEnd('/') + "/")],
                plan.LocalDirectory,
                cancellationToken);

            if (result is not Shell.ShellExecuteSuccess success)
                return result;

            standardOutput.Append(success.StandardOutput);
            errorOutput.Append(success.ErrorOutput);
        }

        return new Shell.ShellExecuteSuccess(0, standardOutput.ToString(), errorOutput.ToString());
    }

    /// <summary>
    /// Creates the remote directories with an <c>sftp</c> batch of <c>-mkdir</c> commands: the leading <c>-</c>
    /// ignores the error of a directory that already exists.
    /// </summary>
    private async Task<Shell.ShellExecuteResult> CreateRemoteDirectoriesAsync(IReadOnlyList<string> directories, CancellationToken cancellationToken)
    {
        if (directories.Count == 0)
            return new Shell.ShellExecuteSuccess(0, "", "");

        var batchFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllLinesAsync(
                batchFile,
                directories.Select(directory => $"-mkdir \"{directory.Replace("\\", "\\\\").Replace("\"", "\\\"")}\""),
                cancellationToken);

            return await Shell.Execute(
                "sftp",
                [.. options.ToScpCommandArgs(), "-b", batchFile, options.FileTransferDestination],
                workingDirectory: null,
                cancellationToken);
        }
        finally
        {
            File.Delete(batchFile);
        }
    }

    /// <summary>Each OpenSSH process is disposed at the end of its operation.</summary>
    public void Dispose() { }
}

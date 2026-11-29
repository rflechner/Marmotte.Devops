using System.Text;

namespace Marmotte.Devops.Deploy;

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
        StringBuilder output = new();

        Shell.ExecuteInteractiveAction OnOutput(string line)
        {
            output.AppendLine(line);
            return new Shell.DoNothingOnExecuteInteractiveOutput();
        }

        await Shell.ExecuteInteractive("ssh", [..options.ToSshCommandArgs(), "hostname"], OnOutput, workingDirectory: null, cancellationToken);
        
        return output.ToString();
    }

    /// <summary>
    /// Executes a command on the remote SSH host and returns the shell execution result.
    /// </summary>
    /// <param name="command">The command to execute on the remote SSH host.</param>
    /// <param name="cancellationToken">A token used to cancel the remote command execution.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the outcome of the remote command execution.</returns>
    public Task<Shell.ShellExecuteResult> ExecuteRemoteCommand(string command, CancellationToken cancellationToken = default)
    {
        return Shell.Execute("ssh", [..options.ToSshCommandArgs(), command], workingDirectory: null, cancellationToken);
    }
    
}
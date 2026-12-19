namespace Marmotte.Devops.Deploy;

/// <summary>
/// A deployment connection over SSH or Windows PowerShell Remoting.
/// </summary>
/// <remarks>
/// Implementations define the transport and authentication mechanism used to communicate with the remote endpoint.
/// </remarks>
public interface IRemoteSession : IDisposable
{
    /// <summary>
    /// Tests the connection to the remote host.
    /// </summary>
    /// <param name="cancellationToken">A token that can be used to cancel the connection test.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains output produced while testing the connection.
    /// </returns>
    /// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
    Task<string> TestConnection(CancellationToken cancellationToken = default);

    /// <summary>Runs a command in the target's default shell and captures its output and status.</summary>
    Task<Shell.ShellExecuteResult> ExecuteRemoteCommand(string command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs a PowerShell script on a Windows target, binding input strings as parameters.
    /// Returns the output as text and throws on failure. Parameters are never part of the command line.
    /// </summary>
    Task<string> InvokePowerShell(string script, IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Uploads the files targeted by <paramref name="source"/> to <paramref name="remoteDirectory"/>, creating the
    /// remote directories that are missing and replacing the remote files that already exist.
    /// </summary>
    /// <param name="source">
    /// <para>The local files to upload:</para>
    /// <list type="bullet">
    /// <item><description>
    /// a glob, such as <c>publish / "*.dll"</c> or <c>publish / "**" / "*.json"</c>: the files it matches, keeping
    /// their directories relative to the part of the pattern before the first wildcard, so <c>publish/sub/a.json</c>
    /// goes to <c>remoteDirectory/sub/a.json</c>;
    /// </description></item>
    /// <item><description>
    /// a directory: every file in it and in its subdirectories, keeping the tree, but not the directory itself, so
    /// <c>publish/sub/a.json</c> also goes to <c>remoteDirectory/sub/a.json</c>;
    /// </description></item>
    /// <item><description>a file: that file, directly in <paramref name="remoteDirectory"/>.</description></item>
    /// </list>
    /// </param>
    /// <param name="remoteDirectory">
    /// The remote directory, with <c>/</c> separators: relative to the home directory of the remote user, such as
    /// <c>apps/api</c> or <c>~/apps/api</c>, or absolute, such as <c>/opt/api</c> or <c>C:\Apps\Api</c>.
    /// </param>
    /// <param name="cancellationToken">A token that stops the upload and kills the running transfer.</param>
    /// <returns>
    /// The result of the transfer: a success when every file was copied, the first failure otherwise, or
    /// <see cref="Shell.ShellExecuteNotStarted"/> when <paramref name="source"/> targets no file.
    /// </returns>
    /// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
    Task<Shell.ShellExecuteResult> Upload(PathInfo source, string remoteDirectory, CancellationToken cancellationToken = default);
}

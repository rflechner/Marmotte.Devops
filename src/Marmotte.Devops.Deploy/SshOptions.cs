namespace Marmotte.Devops.Deploy;

/// <summary>
/// Represents SSH connection settings used to build command-line arguments for SSH and SCP operations.
/// </summary>
/// <param name="Username">
/// The optional user name for the remote connection.
/// </param>
/// <param name="Host">
/// The remote host name or address to connect to.
/// </param>
/// <param name="Port">
/// The SSH port used for the connection.
/// </param>
/// <param name="Identity">
/// The optional path to an identity file used for key-based authentication.
/// </param>
public record SshOptions(string? Username, string Host, int Port = 22, string? Identity = null)
{
    /// <summary>
    /// The SSH destination: <c>user@host</c>, or the host alone when <see cref="Username"/> is empty, so that the
    /// SSH configuration chooses the user.
    /// </summary>
    public string Destination => string.IsNullOrEmpty(Username) ? Host : $"{Username}@{Host}";

    /// <summary>
    /// The destination of <c>scp</c> and <c>sftp</c>, as <see cref="Destination"/> with an IPv6 address in brackets,
    /// such as <c>user@[::1]</c>, so that its colons are not read as the separator of a remote path.
    /// </summary>
    public string FileTransferDestination
    {
        get
        {
            var host = Host.Contains(':') ? $"[{Host}]" : Host;
            return string.IsNullOrEmpty(Username) ? host : $"{Username}@{host}";
        }
    }

    /// <summary>
    /// Builds the <c>scp</c> target of a remote path: <c>user@host:path</c>.
    /// </summary>
    /// <param name="remotePath">
    /// The remote path, relative to the home directory of the remote user, or absolute.
    /// </param>
    public string ToScpTarget(string remotePath) => $"{FileTransferDestination}:{remotePath}";

    /// <summary>
    /// Builds the command-line arguments used to start an SSH connection with the configured host, port, and optional identity file.
    /// </summary>
    /// <return>
    /// An array of SSH command arguments including non-interactive connection options, the configured port, optional identity-file options, and the target host.
    /// </return>
    public string[] ToSshCommandArgs()
    {
        string[] options = ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15"];
        if (Identity is not null)
            options = [.. options, "-i", Path.GetFullPath(Identity), "-o", "IdentitiesOnly=yes"];
        
        return [.. options, "-p", Port.ToString(), Destination];
    }

    /// <summary>
    /// Creates the command-line arguments used when invoking SCP with non-interactive connection settings, an optional identity file, and the configured port.
    /// </summary>
    /// <return>
    /// An array of SCP command arguments containing connection options, optional identity-file options, and the port option formatted for SCP.
    /// </return>
    /// <remarks><c>sftp</c> takes the same options, so they are also used to create remote directories.</remarks>
    public string[] ToScpCommandArgs()
    {
        string[] options = ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15"];

        if (Identity is not null)
            options = [.. options, "-i", Path.GetFullPath(Identity), "-o", "IdentitiesOnly=yes"];

        return [.. options, "-P", Port.ToString()];
    }
    
}
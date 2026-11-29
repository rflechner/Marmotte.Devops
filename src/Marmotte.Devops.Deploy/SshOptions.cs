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
        
        return [.. options, "-p", Port.ToString(), Host];
    }

    /// <summary>
    /// Creates the command-line arguments used when invoking SCP with non-interactive connection settings, an optional identity file, and the configured port.
    /// </summary>
    /// <return>
    /// An array of SCP command arguments containing connection options, optional identity-file options, and the port option formatted for SCP.
    /// </return>
    public string[] ToScpCommandArgs()
    {
        string[] options = ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15"];

        if (Identity is not null)
            options = [.. options, "-i", Path.GetFullPath(Identity), "-o", "IdentitiesOnly=yes"];

        return [.. options, "-P", Port.ToString()];
    }
    
}
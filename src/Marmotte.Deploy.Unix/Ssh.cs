using Marmotte.Devops.Deploy;

namespace Marmotte.Deploy.Unix;

/// <summary>
/// Provides factory methods for opening SSH remote sessions.
/// </summary>
/// <remarks>
/// Creates SSH session instances from connection settings such as user name, host, port, and identity file, and validates the connection before returning the session.
/// </remarks>
public class Ssh
{
    /// <summary>
    /// Opens an SSH remote session to the specified host and validates the connection before returning.
    /// </summary>
    /// <param name="username">The user name to use when connecting to the remote host, or null to use the default SSH user.</param>
    /// <param name="host">The remote host name or IP address to connect to.</param>
    /// <param name="port">The SSH port on the remote host.</param>
    /// <param name="identity">The path to the SSH identity file to use for authentication, or null to use the default SSH configuration.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the connection validation operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the established remote session.</returns>
    public static async Task<IRemoteSession> Open(
        string? username,
        string host,
        int port = 22,
        string? identity = null,
        CancellationToken cancellationToken = default)
    {
        var session = new SshSession(new SshOptions(username, host, port, identity));
        var result = await session.TestConnection(cancellationToken);
        if (string.IsNullOrWhiteSpace(result))
        {
            throw new InvalidOperationException("Connection validation failed.");
        }

        return session;
    }
}
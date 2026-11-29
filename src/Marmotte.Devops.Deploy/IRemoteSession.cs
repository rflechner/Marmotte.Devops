namespace Marmotte.Devops.Deploy;

/// <summary>
/// Represents an established remote session that can validate connectivity to a remote host.
/// </summary>
/// <remarks>
/// Implementations define the transport and authentication mechanism used to communicate with the remote endpoint.
/// </remarks>
public interface IRemoteSession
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
}
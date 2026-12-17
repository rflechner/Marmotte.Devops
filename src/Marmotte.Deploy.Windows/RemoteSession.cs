using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Runtime.Versioning;

namespace Marmotte.Deploy.Windows;

/// <summary>
/// A synchronous, reusable PowerShell Remoting session over WSMan.
/// Uses the current Windows identity; does not change WinRM configuration.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RemoteSession : IDisposable
{
    private readonly Runspace _runspace;

    private RemoteSession(Runspace runspace) => _runspace = runspace;

    /// <summary>
    /// Connects to the standard Windows PowerShell endpoint using integrated authentication.
    /// </summary>
    public static RemoteSession Connect(string computerName = "localhost", bool useSsl = false, int? port = null)
        => ConnectCore(computerName, useSsl, port, null);

    public static RemoteSession Connect(string computerName, PSCredential credential, bool useSsl = true, int? port = null)
        => ConnectCore(computerName, useSsl, port, credential ?? throw new ArgumentNullException(nameof(credential)));

    private static RemoteSession ConnectCore(string computerName, bool useSsl, int? port, PSCredential? credential)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WSMan remoting requires Windows for this helper.");

        ArgumentException.ThrowIfNullOrWhiteSpace(computerName);

        var endpoint = new UriBuilder(
            useSsl ? "https" : "http",
            computerName,
            port ?? (useSsl ? 5986 : 5985),
            "wsman").Uri;

        var connection = new WSManConnectionInfo(endpoint)
        {
            AuthenticationMechanism = AuthenticationMechanism.Negotiate,
            OpenTimeout = 30_000,
            OperationTimeout = 60_000
        };

        if (credential is not null) connection.Credential = credential;

        var runspace = RunspaceFactory.CreateRunspace(connection);
        try
        {
            runspace.Open();
            return new RemoteSession(runspace);
        }
        catch
        {
            runspace.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Invokes a command in the remote runspace and returns its PowerShell objects.
    /// Parameters are bound individually, not interpolated into scripts.
    /// Terminating and non-terminating PowerShell errors fail the invocation.
    /// </summary>
    public IReadOnlyList<PSObject> Invoke(
        string commandName,
        IReadOnlyDictionary<string, object?>? parameters = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);

        return Execute(commandName, parameters, false);
    }

    internal IReadOnlyList<PSObject> Script(string script, Dictionary<string, object?> parameters)
        => Execute(script, parameters, true);

    private IReadOnlyList<PSObject> Execute(string commandName, IReadOnlyDictionary<string, object?>? parameters, bool script)
    {
        using var powerShell = PowerShell.Create();
        powerShell.Runspace = _runspace;
        if (script) powerShell.AddScript(commandName, useLocalScope: true);
        else powerShell.AddCommand(commandName);

        if (parameters is not null)
        {
            foreach (var (name, value) in parameters)
                powerShell.AddParameter(name, value);
        }

        var output = powerShell.Invoke();

        if (powerShell.HadErrors)
            throw new InvalidOperationException(
                $"Remote operation failed: {string.Join(Environment.NewLine, powerShell.Streams.Error)}");

        return output.ToArray();
    }

    public void Dispose() => _runspace.Dispose();
}

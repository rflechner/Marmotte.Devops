using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Runtime.Versioning;
using Marmotte.Devops;
using Marmotte.Devops.Deploy;
using PathInfo = Marmotte.Devops.PathInfo;

namespace Marmotte.Deploy.Windows;

/// <summary>
/// A reusable local PowerShell session or a remote session over WSMan.
/// </summary>
public sealed class RemoteSession : IRemoteSession
{
    private readonly Runspace _runspace;

    private RemoteSession(Runspace runspace) => _runspace = runspace;

    /// <summary>Runs PowerShell in the current process without opening a WinRM connection.</summary>
    public static RemoteSession Local() => Open(RunspaceFactory.CreateRunspace());

    /// <summary>
    /// Connects to the standard Windows PowerShell endpoint using integrated authentication.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static RemoteSession Connect(string computerName = "localhost", bool useSsl = false, int? port = null)
        => ConnectCore(computerName, useSsl, port, null);

    [SupportedOSPlatform("windows")]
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

        return Open(RunspaceFactory.CreateRunspace(connection));
    }

    private static RemoteSession Open(Runspace runspace)
    {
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

        using var powerShell = PowerShell.Create();
        powerShell.Runspace = _runspace;
        BindParameters(powerShell.AddCommand(commandName), parameters);
        var output = powerShell.Invoke();
        CheckErrors(powerShell);
        return output.ToArray();
    }

    /// <inheritdoc/>
    public async Task<string> TestConnection(CancellationToken cancellationToken = default) =>
        (await InvokePowerShell("[Environment]::MachineName", cancellationToken: cancellationToken)).Trim();

    /// <inheritdoc/>
    public async Task<Shell.ShellExecuteResult> ExecuteRemoteCommand(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        try
        {
            // Reset the native exit status because the runspace is reused by successive steps.
            var output = await ScriptAsync("""
                param($command)
                $ErrorActionPreference = 'Stop'
                $global:LASTEXITCODE = 0
                & ([scriptblock]::Create($command))
                $global:LASTEXITCODE
                """, new() { ["command"] = command }, cancellationToken);
            if (output.Count == 0 || output[^1].BaseObject is not int exitCode)
                return new Shell.ShellExecuteFailure(1, string.Join(Environment.NewLine, output),
                    "The command ended the PowerShell pipeline before returning its exit status.");
            var text = string.Join(Environment.NewLine, output.SkipLast(1));
            return exitCode == 0
                ? new Shell.ShellExecuteSuccess(0, text, "")
                : new Shell.ShellExecuteFailure(exitCode, text, "");
        }
        catch (Exception error) when (error is RuntimeException or InvalidOperationException)
        {
            return new Shell.ShellExecuteFailure(1, "", error.Message);
        }
    }

    /// <inheritdoc/>
    public async Task<string> InvokePowerShell(string script, IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        var output = await ScriptAsync(script, parameters?.ToDictionary(p => p.Key, p => (object?)p.Value), cancellationToken);
        return string.Join(Environment.NewLine, output);
    }

    /// <inheritdoc/>
    public async Task<Shell.ShellExecuteResult> Upload(PathInfo source, string remoteDirectory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plan = UploadPlan.Create(source, remoteDirectory);
        if (plan.RelativeFiles.Count == 0)
            return new Shell.ShellExecuteNotStarted("WinRM", $"No file matches {source}.");

        var buffer = new byte[48 * 1024];
        try
        {
            foreach (var file in plan.RelativeFiles)
            {
                using var stream = File.OpenRead(plan.LocalDirectory / file);
                var path = UploadPlan.JoinRemote(plan.RemoteDirectory, file);
                var first = true;
                do
                {
                    var count = await stream.ReadAsync(buffer, cancellationToken);
                    if (count == 0 && !first) break;

                    await ScriptAsync("""
                        param($path, $chunk, $first)
                        $ErrorActionPreference = 'Stop'
                        if (![IO.Path]::IsPathRooted($path)) { $path = [IO.Path]::Combine($HOME, $path) }
                        if ($first) {
                            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
                            $mode = [IO.FileMode]::Create
                        } else { $mode = [IO.FileMode]::Append }
                        $bytes = [Convert]::FromBase64String($chunk)
                        $s = [IO.File]::Open($path, $mode)
                        try { $s.Write($bytes, 0, $bytes.Length) } finally { $s.Dispose() }
                        """, new()
                    {
                        ["path"] = path, ["chunk"] = Convert.ToBase64String(buffer, 0, count), ["first"] = first
                    }, cancellationToken);
                    first = false;
                } while (stream.Position < stream.Length);
            }
            return new Shell.ShellExecuteSuccess(0, "", "");
        }
        catch (Exception error) when (error is RuntimeException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new Shell.ShellExecuteFailure(1, "", error.Message);
        }
    }

    private async Task<IReadOnlyList<PSObject>> ScriptAsync(string script, Dictionary<string, object?>? parameters,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var powerShell = PowerShell.Create();
        powerShell.Runspace = _runspace;
        BindParameters(powerShell.AddScript(script, useLocalScope: true), parameters);
        var invocation = powerShell.InvokeAsync();
        using var registration = cancellationToken.Register(powerShell.Stop);
        try
        {
            var output = await invocation;
            CheckErrors(powerShell);
            return output.ToArray();
        }
        catch (PipelineStoppedException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static void BindParameters(PowerShell powerShell, IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null) return;
        foreach (var (name, value) in parameters)
            powerShell.AddParameter(name, value);
    }

    private static void CheckErrors(PowerShell powerShell)
    {
        if (powerShell.HadErrors)
            throw new InvalidOperationException(
                $"Remote operation failed: {string.Join(Environment.NewLine, powerShell.Streams.Error)}");
    }

    public void Dispose() => _runspace.Dispose();
}

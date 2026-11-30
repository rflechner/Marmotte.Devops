# Marmotte.Devops — Windows remoting proof of concept

[`Marmotte.Deploy.Windows`](../src/Marmotte.Deploy.Windows) is the experimental,
agentless Windows deployment component of [Marmotte.Devops](../README.md#build-and-deploy).
It is separate from the `Marmotte.Devops.Build` library and is exercised by
[`deploy-winrm.cs`](../deploy-winrm.cs). It uses
the Microsoft PowerShell SDK and a WSMan runspace, not a child process or an
Azure DevOps deployment agent. The default endpoint is Windows PowerShell
(`Microsoft.PowerShell`), so PowerShell 7 need not be installed on the target.

> ⚠️ **Not ready: not fully tested.** Windows remoting is not ready for use. It has
> only been tried as a loopback smoke test on a development machine: remote hosts,
> domain authentication (Kerberos), HTTPS endpoints, firewall rules and permissions
> on real servers have not been validated. Its API and behavior may change or be
> removed. Do not use it for real deployments; prefer the
> [SSH deployment](ssh-deploy.md) for experiments.

## Local smoke test

On a trusted private network, open **Windows PowerShell 5.1 as administrator**.
On a dedicated development machine, enable remoting if it is not already
configured:

```powershell
Enable-PSRemoting -Force
Test-WSMan localhost
$session = New-PSSession -ComputerName localhost
Remove-PSSession $session
```

Enabling remoting changes the machine's WinRM listeners, session configuration
and firewall rules. Do not run this on public networks or expose WinRM to the
internet. On managed machines, follow your administrator's policy.

From the repository root, still in the elevated terminal, with the .NET 11 SDK:

```powershell
dotnet run --file deploy-winrm.cs
```

Expected output (values depend on the machine):

```text
Remote computer: MY-PC
Remote file: C:\Users\my-user\AppData\Local\Temp\marmotte-deploy-<unique-id>.txt
Remote write/read verification succeeded.
```

The example opens a real loopback remoting session, discovers the remote TEMP
folder, writes a unique text file using New-Item, and reads it back with
Get-Content to verify the exact payload sent by the client. It deliberately
leaves the file on the target for manual inspection and does not overwrite
existing files. It closes the session even if a command fails and exits
nonzero on failure. No password is requested by the example;
the connection uses the Windows identity of the calling process.

For a trusted remote host with WinRM already configured and permissions granted,
you can pass its DNS name:

```powershell
dotnet run --file deploy-winrm.cs -- server.example.test
```

The helper supports HTTP (5985) or HTTPS (5986) with normal certificate
validation. It uses Negotiate authentication (Kerberos or NTLM as appropriate);
it does not enable Basic, CredSSP, TrustedHosts or certificate bypasses. Prefer
domain Kerberos or properly configured HTTPS for remote deployments. A localhost
test does not establish that domain authentication, firewall rules or a remote
server's permissions work.

## Scope

- Reusable synchronous session and parameterized command invocation.
- Windows only at runtime; the project is built with `Marmotte.Devops.slnx` but is not
  packable yet. The separate [SSH deployment proof of concept](ssh-deploy.md)
  uses OpenSSH for cross-platform remote commands and file transfers.
- No publishing changes, no remote configuration changes by the example (only a uniquely named
  temporary text file), no
  automatic deployment and no remoting requirement for the normal CI tests.
- The connection uses a 30-second open timeout and a 60-second WSMan operation
  timeout (not an overall command deadline).
- Binary/package uploads, service management, explicit credentials, cancellation and
  rollback are intentionally deferred until the transport is validated.

References:
- [PowerShell remoting requirements](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_remote_requirements?view=powershell-5.1)
- [Microsoft.PowerShell.SDK 7.7.0](https://www.nuget.org/packages/Microsoft.PowerShell.SDK/7.7.0)

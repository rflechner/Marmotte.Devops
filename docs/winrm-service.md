# Windows service deployment POC

From the repository root with .NET 11, preview the sample and run the standalone checks on any OS.

```sh
dotnet run --file deploy-service.cs -- --show-plan
dotnet run --file tests/WinRmPlanTests.cs
```

The sample defaults to preview. It does not open a session, read secrets or require the ZIP.
The original `deploy-winrm.cs` connectivity sample is unchanged.

## Compose a deployment

```csharp
Remote<string> Steps() =>
    from host in ComputerName()
    from name in WindowsService.Install(package, account, settings)
    select $"{name} started on {host}";

Console.WriteLine(Deploy.ShowPlan(Steps));
Deploy.Run(() => RemoteSession.Connect("worker01", useSsl: true), Steps);
```

See [deploy-service.cs](../deploy-service.cs) for the complete example. Helpers are ordinary
functions returning `Remote<T>`. Use `Remote.Return` for a pure value and
`Remote.Step(description, preview, execute, undo)` for a custom operation.
LINQ projections and bind functions also run during preview. Keep them pure.
A branch on a preview value only shows that path. The built-in service helper explicitly
describes both installation and update. All execution delegates share one session.
An undo callback is registered after a successful step. Handle partial failures inside
custom steps. Compensations run in reverse order and failures are aggregated.

## Try it on a disposable Windows host

Use Windows with WinRM over HTTPS, a trusted certificate, and permission to manage services.
Use the current identity or supply both WINRM_USER and WINRM_PASSWORD via pipeline secrets.
No credentials go on the command line. The sample expects the following inputs.

- A trusted ZIP containing MarmotteWorker.exe and appsettings.json at its root. The executable must implement a Windows service.
- An existing, access-controlled C:\Apps parent. Give the service account read and execute access inherited by new directories. Use a dedicated directory without links or junctions.
- DEPLOY_ENVIRONMENT to replace the existing string at Deployment:Environment in strict JSON. Use simple JSON compatible with Windows PowerShell conversion. Formatting and property order can change.
- SERVICE_USER and SERVICE_PASSWORD for first installation only. Grant the account Log on as a service in advance.

```powershell
dotnet run --file deploy-service.cs -- --apply worker01.example.com .\publish.zip
```

Apply transfers chunks, verifies SHA-256 and stages the package before downtime.
An existing service must point directly at the expected executable without arguments.
A pre-existing directory without a matching service is rejected. Existing accounts and
recovery policies stay unchanged. A new service uses automatic startup and restarts
after 5, 30 and 60 seconds on successive failures.

The old directory is moved aside and zipped alongside the installation. A failure before
commit triggers best-effort rollback using the original directory, including restoring
the prior running state or removing a newly created service. A successful run removes
the old directory and keeps the rollback ZIP. Cleanup failures after commit require
manual cleanup. Protect and expire backups as they may contain secrets.

Serialize deployments to the same service. This POC checks Running, not application health.
Connection loss, termination of the runner or a failed compensation may require manual
recovery. Inspect the service, sibling folders and ZIP before retrying.

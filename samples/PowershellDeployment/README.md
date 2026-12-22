# Kestrel API as a Windows service

From the repository root, use the .NET 11 SDK to publish the .NET 10 worker
for Windows x64. The self-contained output includes the .NET and ASP.NET Core
runtimes. The target machine needs no separate .NET installation.

```powershell
dotnet run --file samples/PowershellDeployment/build.cs
./artifacts/marmotte-worker/MarmotteWorker.exe
```

In another terminal on the same host, check the API.

```powershell
Invoke-RestMethod http://127.0.0.1:5080/health
Invoke-RestMethod http://127.0.0.1:5080/api/status
```

The health endpoint returns `Healthy`. The status endpoint reports the service
name, deployment environment and current UTC time. Kestrel listens on loopback
by default. Set `Urls` in `appsettings.json` to change the listening address.

## Run as a local Windows service

Stop the console instance first to free the port. Run the following command
from the repository root in an elevated PowerShell terminal. The local sample
runs as `LocalSystem`, so protect the published files from untrusted writes.

```powershell
dotnet run --file samples/PowershellDeployment/deploy.cs
```

The script installs a missing service and starts a stopped one. It leaves a
running instance in place. It waits up to 30 seconds for the service to run
and for `/health` to return a successful HTTP response with the body `Healthy`.

To stop and remove the service, run the command below. You can also use
`-u` or `/uninstall`. The published files remain in place. Running the command
again after removal succeeds.

```powershell
dotnet run --file samples/PowershellDeployment/deploy.cs -- --uninstall
```

## Package and deploy

Stop the console instance and package the entire publish directory so the
executable, configuration and runtime files are at the root of the ZIP.

```powershell
Compress-Archive -Path artifacts/marmotte-worker/* -DestinationPath artifacts/marmotte-worker.zip -Force
dotnet run --file deploy-service.cs -- --show-plan
```

Follow the [Windows service deployment guide](../../docs/winrm-service.md)
to configure credentials and deploy `artifacts/marmotte-worker.zip`. The installer uses
`MarmotteWorker.exe` and sets `Deployment:Environment` from `DEPLOY_ENVIRONMENT`.

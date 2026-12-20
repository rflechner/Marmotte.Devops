# Kestrel API as a Windows service

Run these commands from the repository root. The sample targets .NET 10 and
uses the same executable for console runs and the Windows service manager.

```powershell
dotnet run --project samples/PowershellDeployment/PowershellDeploymentSample
```

In another terminal on the same host, check the API.

```powershell
Invoke-RestMethod http://127.0.0.1:5080/health
Invoke-RestMethod http://127.0.0.1:5080/api/status
```

The health endpoint returns `Healthy`. The status endpoint reports the service
name, deployment environment and current UTC time. Kestrel listens on loopback
by default. Set `Urls` in `appsettings.json` to change the listening address.

## Package and deploy

The target needs the ASP.NET Core 10 runtime for Windows x64.

```powershell
dotnet publish samples/PowershellDeployment/PowershellDeploymentSample -c Release -r win-x64 --self-contained false -o artefacts/powershell-service/publish
Compress-Archive -Path artefacts/powershell-service/publish/* -DestinationPath artefacts/powershell-service/publish.zip -Force
dotnet run --file deploy-service.cs -- --show-plan
```

Follow the [Windows service deployment guide](../../docs/winrm-service.md)
to configure credentials and deploy the ZIP. The installer uses
`MarmotteWorker.exe` and sets `Deployment:Environment` from `DEPLOY_ENVIRONMENT`.
Stop the console instance before starting the service on the same port.

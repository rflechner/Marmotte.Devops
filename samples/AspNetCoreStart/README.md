# ASP.NET Core integration tests

This sample starts two distinct ASP.NET Core APIs (Customer and Billing) with the
same fixed HTTPS endpoint in their respective appsettings.json files, replaces
both ports with OS-assigned ports, waits for health checks, and runs an xUnit
integration test project against the two live applications. Both applications
are stopped when the target finishes, including on failure or cancellation.
There is no database or Docker dependency.

From the repository root, with the .NET 11 SDK:

```sh
dotnet run --file samples/AspNetCoreStart/build.cs
dotnet run --file samples/AspNetCoreStart/build.cs -- --plan
```

The sample references the local Marmotte.Devops.Build project so it can be run
before the feature is published on NuGet. In your own repository, replace the
project directive with `#:package Marmotte.Devops.Build@*-*` once available.

## Endpoint discovery

Both APIs opt into `AspNetCore.EndpointDiscoveryMode.AddressFile`.
The shared [EndpointPublisher.cs](Shared/EndpointPublisher.cs) reads
`IServerAddressesFeature` after `StartAsync` and atomically publishes a JSON
array of the actual listening URLs to the unique file supplied by the helper.
Hosting logs are deliberately set to Warning: this mode works without
the "Now listening on:" messages.

The Integration launch profile is selected for each app, and the test checks
the profile's environment and the independent addresses.

The script generates a short-lived self-signed HTTPS certificate with a
loopback IP subject alternative name. Health checks and tests pin its SHA-256
fingerprint; no certificate is installed on the machine, and no blanket TLS
validation bypass is used. The PFX and handshake directories are temporary.

Multiple builds on the same machine can use distinct Kestrel ports without
checking for free ports first. Use separate checkout/build output directories
for simultaneous builds of the same source tree to avoid compiler output
conflicts.

See the [ASP.NET Core guide](../../docs/aspnetcore.md) for the full API.

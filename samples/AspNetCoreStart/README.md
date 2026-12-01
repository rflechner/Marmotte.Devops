# ASP.NET Core integration tests

This sample starts two distinct ASP.NET Core APIs (Customer and Billing) with the
same fixed HTTPS endpoint in their respective appsettings.json files, replaces
both ports with OS-assigned ports, waits for health checks, and runs an xUnit
integration test project against the two live applications. Both applications
are stopped when the target finishes, including on failure or cancellation.
There is no database or Docker dependency.

The sample uses the existing ASP.NET Core HTTPS development certificate.
Check that it is installed and trusted before running the build:

```sh
dotnet dev-certs https --check --trust
```

If needed, prepare the machine once with `dotnet dev-certs https --trust`.
The build script does not create, export or trust certificates.

From the repository root, with the .NET 11 SDK:

```sh
dotnet run --file samples/AspNetCoreStart/build.cs
dotnet run --file samples/AspNetCoreStart/build.cs -- --plan
```

The xUnit test is marked `Explicit` because it requires the two running APIs.
A regular `dotnet test --solution Marmotte.Devops.slnx` skips it. The sample
script enables it with `--explicit on` after starting the APIs and passes their
URLs to the test process. Missing URLs still fail an explicitly requested run.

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

The APIs listen over HTTPS on `127.0.0.1` with OS-assigned ports. Kestrel uses
the development certificate automatically. Health checks and integration tests
use normal TLS validation, so the certificate must be trusted by the clients
and valid for `127.0.0.1`. The address-file handshake directories are temporary.

Multiple builds on the same machine can use distinct Kestrel ports without
checking for free ports first. Use separate checkout/build output directories
for simultaneous builds of the same source tree to avoid compiler output
conflicts.

## CI

The [NuGet workflow](../../.github/workflows/publish-nuget.yml) runs this sample
in a dedicated step before building, testing and publishing the packages.
It prepares the development certificate for the temporary Ubuntu runner:

```sh
export SSL_CERT_DIR="$HOME/.aspnet/dev-certs/trust:${SSL_CERT_DIR:-/usr/lib/ssl/certs}"
dotnet dev-certs https --trust
dotnet run --file samples/AspNetCoreStart/build.cs
```

`SSL_CERT_DIR` includes the development certificate directory alongside the
existing OpenSSL trust directories. See Microsoft's
[Linux HTTPS setup](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl?view=aspnetcore-11.0#openssl-trust).
The test uses normal TLS validation in CI as well as locally.

See the [ASP.NET Core guide](../../docs/aspnetcore.md) for the full API.

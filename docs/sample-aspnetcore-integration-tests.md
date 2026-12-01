# Integration testing with two HTTPS APIs

Run integration tests against two real ASP.NET Core services without Docker,
a database, fixed ports, or a separate script to stop the services afterward.
The same C# build script can be used locally and on a CI runner.

[Browse the sample source](../samples/AspNetCoreStart/README.md) ·
[Open the complete build.cs](../samples/AspNetCoreStart/build.cs) ·
[AspNetCore API guide](aspnetcore.md)

## The problem

Imagine a repository that depends on two API projects, possibly checked out as
Git submodules. Integration tests need both services to be reachable over HTTPS.
Each API has a launch profile for tests and a configured Kestrel HTTPS endpoint.

Starting them with fixed ports can fail when another build runs on the same
machine. Looking for a free port before starting the process is not enough:
another process can bind that port between the check and Kestrel's startup.
And if the tests fail, both services still need to be stopped.

Marmotte addresses this with OS-assigned ports, explicit endpoint discovery
and disposable application sessions.

## The sample structure

The runnable sample uses two independent projects in the same repository,
rather than external Git submodules, to keep it self-contained.

```text
samples/AspNetCoreStart/
  build.cs
  Customer.Api/
    Customer.Api.csproj
    appsettings.json
    Properties/launchSettings.json
  Billing.Api/
    Billing.Api.csproj
    appsettings.json
    Properties/launchSettings.json
  Shared/
    EndpointPublisher.cs
  Integration.Tests/
    Integration.Tests.csproj
    ApiTests.cs
```

Both APIs use the **Integration** launch profile and expose a `/health`
endpoint. Customer serves `/customers/1` and Billing serves `/invoices/1`.
The xUnit test calls both over HTTPS and checks that they report the
expected service and environment, on different ports.

## How the build works

```text
Build Customer.Api, Billing.Api and Integration.Tests
                     |
          +----------+----------+
          |                     |
    Start Customer API    Start Billing API
      HTTPS port 0          HTTPS port 0
          |                     |
     Discover URL          Discover URL
          +----------+----------+
                     |
            Wait for health checks
                     |
          Pass both URLs to xUnit
                     |
              Integration tests
                     |
            Dispose both sessions
```

The `Build` target compiles the three projects. The `IntegrationTests`
target depends on it and owns the two running application sessions.
If a startup, health check or test fails, C# scope-based disposal stops the
sessions that were successfully started. The startup helper also cleans up
a process that fails before its session is returned.

## Let Kestrel assign the ports

Both APIs deliberately contain the same setting in their configuration:

```json
{
  "Kestrel": {
    "Endpoints": {
      "Https": {
        "Url": "https://localhost:5001"
      }
    }
  }
}
```

With `DynamicPorts = true`, Marmotte passes the following override to
each child process, without changing its configuration files:

```text
Kestrel__Endpoints__Https__Url=https://127.0.0.1:0
```

The operating system chooses and binds the port when Kestrel opens its
listener. Each session gets its own port without a probe-and-release race.
The API uses the IPv4 loopback address, not `localhost:0`.

For example, two independent builds could receive the following ports
(the numbers are illustrative):

| Build | Customer API | Billing API |
| --- | --- | --- |
| A | 52104 | 52105 |
| B | 52106 | 52107 |

Each build passes only its own addresses to its test process. Use separate
checkout or build output directories for concurrent builds of the same
source tree, and configure any additional fixed endpoints independently.

## Discover the real endpoints without logs

When you control the APIs, select `EndpointDiscoveryMode.AddressFile`.
Marmotte creates a unique temporary directory and passes the expected
address-file path through `MARMOTTE_ASPNETCORE_ENDPOINTS_FILE`.

After `StartAsync` completes, each API obtains the actual addresses from
ASP.NET Core's `IServerAddressesFeature`, then atomically publishes a JSON
array. The shared sample code looks like this:

```csharp
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

// After mapping the API routes:
await app.StartAsync();

if (Environment.GetEnvironmentVariable(
        "MARMOTTE_ASPNETCORE_ENDPOINTS_FILE") is { Length: > 0 } path)
{
    var addresses = app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses;

    await File.WriteAllTextAsync(
        path + ".tmp", JsonSerializer.Serialize(addresses.ToArray()));
    File.Move(path + ".tmp", path);
}

await app.WaitForShutdownAsync();
```

This opt-in handshake does not require the API to reference Marmotte.
The file is unique to each invocation and is removed by the helper. The
sample deliberately sets the hosting log level to Warning to show that
address discovery does not depend on the "Now listening on:" messages.

For an API you cannot change, the alternative `HostingLogs` mode works
with the standard hosting console logger. It is less robust when the
application customizes or disables its logging.

## Orchestrate the tests in C#

The following excerpt shows the central part of the sample's
`IntegrationTests` target. The full script defines the project paths and
build configuration first.

```csharp
AspNetCore.StartOptions Configure(
    AspNetCore.StartOptions options, PathInfo project) => options with
{
    Project = project,
    LaunchProfile = "Integration",
    Configuration = configuration,
    NoBuild = true,
    DynamicPorts = true,
    EndpointDiscovery = AspNetCore.EndpointDiscoveryMode.AddressFile
};

await using var customer = await AspNetCore.Start(
    o => Configure(o, customerProject),
    workingDirectory: root, cancellationToken: ct);

await using var billing = await AspNetCore.Start(
    o => Configure(o, billingProject),
    workingDirectory: root, cancellationToken: ct);

await Task.WhenAll(
    customer.WaitForHealthCheck("/health", cancellationToken: ct),
    billing.WaitForHealthCheck("/health", cancellationToken: ct));

await Dotnet.Test(o => o with
{
    Project = testsProject,
    Configuration = configuration,
    NoBuild = true,
    AdditionalArguments = ["--explicit", "on"],
    Environment = o.Environment
        .SetItem("SAMPLE_CUSTOMER_URL", customer.BaseUrl)
        .SetItem("SAMPLE_BILLING_URL", billing.BaseUrl)
}, workingDirectory: root, cancellationToken: ct)
    .ThrowIfNotFailedAsync();
```

`Start` waits for endpoint discovery before returning; the two applications
then run concurrently for the duration of the tests. The health checks run
in parallel. The xUnit process receives the URLs in its own environment,
and `await using` terminates the owned process trees when the scope exits.
A failing test still fails the target.

The xUnit test uses `[Fact(Explicit = true)]`: testing the solution directly
skips it because that command does not start the APIs. The sample script passes
`--explicit on` to run it with both URLs available. An explicit run with missing
URLs fails instead of silently skipping the test.

See the [complete script](../samples/AspNetCoreStart/build.cs) and
[the xUnit test](../samples/AspNetCoreStart/Integration.Tests/ApiTests.cs)
for all the implementation details.

## Use the existing HTTPS development certificate

Kestrel automatically uses the installed ASP.NET Core HTTPS development
certificate. The build does not create or export certificates, pass PFX
passwords or fingerprints, or change the machine's trust configuration.

Health checks and xUnit tests use normal TLS validation. The certificate must
be trusted by the clients and valid for the listening address, `127.0.0.1`.
Check the machine's development certificate before running the sample:

```sh
dotnet dev-certs https --check --trust
```

If needed, prepare the machine once with `dotnet dev-certs https --trust`.

The [NuGet workflow](../.github/workflows/publish-nuget.yml) runs the sample in
its own step before package publication. On its temporary Ubuntu runner, it
prepares the certificate and exposes the trust directory to OpenSSL clients:

```sh
export SSL_CERT_DIR="$HOME/.aspnet/dev-certs/trust:${SSL_CERT_DIR:-/usr/lib/ssl/certs}"
dotnet dev-certs https --trust
dotnet run --file samples/AspNetCoreStart/build.cs
```

See Microsoft's [Linux HTTPS setup](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl?view=aspnetcore-11.0#openssl-trust).
The build script remains the same locally and in CI; certificate preparation
belongs to the runner setup.

## Run it yourself

Requirements: the .NET 11 SDK, Git, and access to the configured NuGet
sources for restoring the projects, plus an installed and trusted HTTPS
development certificate as described above. No SQL Server or Docker is required.

From the repository root:

```sh
dotnet run --file samples/AspNetCoreStart/build.cs -- --plan
dotnet run --file samples/AspNetCoreStart/build.cs
```

The first command prints the target plan. The second runs the build and
integration tests. The two discovered HTTPS URLs are printed to the console
so you can see which ports Kestrel assigned.

The sample references the local Marmotte.Devops.Build project; once the
feature is available in a published package, you can adapt the script to
use the NuGet package instead.

## Adapt it to your project

Replace the sample's project paths with your own API projects or Git
submodules, set the appropriate launch profiles and named Kestrel endpoints,
and pass the discovered URLs to your existing tests. Add any database
setup or other prerequisites as target dependencies when needed; they are
intentionally outside this sample.

For all configuration options, discovery modes, timeout and lifetime behavior,
see [Start ASP.NET Core applications](aspnetcore.md). Browse the
[other samples](samples.md) as the catalog grows.

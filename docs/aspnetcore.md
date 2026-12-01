# Start ASP.NET Core applications

Use `AspNetCore.Start` to keep ASP.NET Core applications alive during a build.
The returned `AspNetCoreSession` implements `IAsyncDisposable`: use
`await using` to stop the owned process tree even if a test or a later startup fails.

```csharp
using Marmotte.Devops.DotnetCli;

await using var customer = await AspNetCore.Start(o => o with
{
    Project = root / "modules" / "Customer" / "Customer.Api.csproj",
    LaunchProfile = "Integration",
    DynamicPorts = true
}, cancellationToken: ct);

await using var billing = await AspNetCore.Start(o => o with
{
    Project = root / "modules" / "Billing" / "Billing.Api.csproj",
    LaunchProfile = "Integration",
    DynamicPorts = true
}, cancellationToken: ct);

await Task.WhenAll(
    customer.WaitForHealthCheck("/health", cancellationToken: ct),
    billing.WaitForHealthCheck("/health", cancellationToken: ct));

await Dotnet.Test(o => o with
{
    Project = root / "tests" / "Integration.Tests.csproj",
    Environment = o.Environment
        .SetItem("Apis__Customer__BaseUrl", customer.BaseUrl)
        .SetItem("Apis__Billing__BaseUrl", billing.BaseUrl)
}, cancellationToken: ct).ThrowIfNotFailedAsync();
```

Use a certificate valid for the listening address and trusted by the clients,
or pass a caller-owned `HttpClient` with an appropriate validation policy to
`WaitForHealthCheck`. The helper never disables TLS validation.
The [runnable sample](sample-aspnetcore-integration-tests.md) uses the existing
ASP.NET Core HTTPS development certificate, which must be installed and trusted
before running the build.

## Dynamic ports

The helper overrides the named Kestrel endpoint URL with
`https://127.0.0.1:0` using an application-specific environment variable
(`Kestrel__Endpoints__Https__Url` by default).
The OS assigns the port when Kestrel binds, so there is no probe/release
race. The original configuration files and parent process environment are
not changed. `localhost:0` is not supported by Kestrel.

The default endpoint name is `Https`. Set `HttpsEndpointName` for a custom
name; set `HttpEndpointName` to also assign an HTTP port. Set the HTTPS name
to null for HTTP-only projects. Set `DynamicPorts = false` to keep configured
ports. The application must use Kestrel's configuration-backed endpoints.
Every additional fixed listener must be independently configured to avoid
collisions. This helper supports one listening address per selected protocol.

### Select a custom HTTP endpoint

Endpoint names are Kestrel configuration keys, not protocol names. For an
HTTP-only API configured with an endpoint named `WebApiHttp`:

```json
{
  "Kestrel": {
    "Endpoints": {
      "WebApiHttp": {
        "Url": "http://localhost:5000"
      }
    }
  }
}
```

Select that key and disable the default HTTPS selection:

```csharp
await using var api = await AspNetCore.Start(o => o with
{
    Project = root / "WebApi" / "WebApi.csproj",
    HttpsEndpointName = null,
    HttpEndpointName = "WebApiHttp"
}, cancellationToken: ct);

await api.WaitForHealthCheck("/health", cancellationToken: ct);
Console.WriteLine(api.BaseUrl); // The discovered HTTP address.
```

With dynamic ports enabled, this sets
`Kestrel__Endpoints__WebApiHttp__Url=http://127.0.0.1:0`. Startup waits only for
the HTTP address, `HttpUrl` and `BaseUrl` expose that address, and `HttpsUrl`
is null. The same selection works with `HostingLogs` and `AddressFile` discovery.

Setting `HttpEndpointName` alone adds HTTP to the default HTTPS selection.
Both protocols are then required before startup completes. For a custom HTTPS
endpoint, set `HttpsEndpointName` to its configuration key instead. Discovery
matches listening URLs by protocol; the endpoint key controls which Kestrel
configuration entry receives the dynamic-port override.

## Discover the actual addresses

There are two explicit discovery modes:

- `HostingLogs` (default): works without changing the app. It listens for the
  standard `Microsoft.Hosting.Lifetime` "Now listening on:" messages and
  requests the built-in simple console formatter. Custom logging pipelines,
  disabled console logging, or multiple listeners of the same protocol can
  prevent reliable discovery.
- `AddressFile` (recommended when you control the app): independent of logging.
  The build passes a unique temporary path through
  `MARMOTTE_ASPNETCORE_ENDPOINTS_FILE` and reads the JSON array of bound
  addresses once it appears. The app must publish atomically after startup.

To use address-file discovery, add this opt-in code to an ASP.NET Core
application in place of its final `app.Run()`:

```csharp
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

// After mapping the endpoints:
await app.StartAsync();

if (Environment.GetEnvironmentVariable("MARMOTTE_ASPNETCORE_ENDPOINTS_FILE") is { Length: > 0 } path)
{
    var addresses = app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses;
    await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(addresses.ToArray()));
    File.Move(path + ".tmp", path);
}

await app.WaitForShutdownAsync();
```

Select `EndpointDiscovery = AspNetCore.EndpointDiscoveryMode.AddressFile` on
each start. The handshake file is private to the invocation and removed by
the helper. An application that never publishes fails at the startup timeout.

## Lifetime and readiness

`Start` returns after the addresses are discovered, or fails on premature
process exit, cancellation, invalid address data, or timeout.
`StartupTimeout` defaults to two minutes, including any build time.
`BaseUrl` prefers HTTPS; `HttpsUrl` and `HttpUrl` expose the selected
individual addresses. `WaitForHealthCheck` retries until the endpoint returns
a 2xx status or until timeout (30 seconds by default). `Completion` allows
the caller to monitor an unexpected process exit during tests.

Cancellation of the start token stops the owned process tree. Disposing the
session also stops it and waits for process exit. This is process termination,
not a graceful application shutdown protocol. Output is streamed without
accumulating the complete process logs in memory.

For a complete runnable example with two APIs and an xUnit project, see
[Two APIs and integration tests](sample-aspnetcore-integration-tests.md).

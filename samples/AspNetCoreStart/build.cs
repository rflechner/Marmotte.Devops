#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:project "../../src/Marmotte.Devops/Marmotte.Devops.csproj"
#:project "../../src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj"

using Marmotte.Devops;
using Marmotte.Devops.DotnetCli;
using Spectre.Console;
using static Marmotte.Devops.Build.Targets;

var root = Runtime.GetScriptDirectory();
var customerProject = root / "Customer.Api" / "Customer.Api.csproj";
var billingProject = root / "Billing.Api" / "Billing.Api.csproj";
var testsProject = root / "Integration.Tests" / "Integration.Tests.csproj";
const string configuration = "Release";

Target("Build", async ct =>
{
    foreach (var project in new[] { customerProject, billingProject, testsProject })
    {
        await Dotnet.Build(o => o with
        {
            Project = project,
            Configuration = configuration
        }, workingDirectory: root, cancellationToken: ct).ThrowIfNotFailedAsync();
    }
});

Target("IntegrationTests", ["Build"], async ct =>
{
    AspNetCore.StartOptions Configure(AspNetCore.StartOptions options, PathInfo project) => options with
    {
        Project = project,
        LaunchProfile = "Integration",
        Configuration = configuration,
        NoBuild = true,
        DynamicPorts = true,
        EndpointDiscovery = AspNetCore.EndpointDiscoveryMode.AddressFile
    };

    // Both applications stay alive throughout the tests. If the second start or
    // any health check/test fails, await using also stops the first application.
    await using var customer = await AspNetCore.Start(o => Configure(o, customerProject),
        workingDirectory: root, cancellationToken: ct);
    await using var billing = await AspNetCore.Start(o => Configure(o, billingProject),
        workingDirectory: root, cancellationToken: ct);

    AnsiConsole.MarkupLine($"[blue]Customer API:[/] {customer.BaseUrl}");
    AnsiConsole.MarkupLine($"[blue]Billing API:[/] {billing.BaseUrl}");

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
    }, workingDirectory: root, cancellationToken: ct).ThrowIfNotFailedAsync();
});

return await RunTarget(args, defaultTarget: "IntegrationTests");

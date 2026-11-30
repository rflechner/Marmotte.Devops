#!/usr/bin/env dotnet
#:project "../../src/Marmotte.Devops/Marmotte.Devops.csproj"
#:project "../../src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj"

using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Marmotte.Devops;
using Marmotte.Devops.DotnetCli;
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
    // An ephemeral certificate with a loopback IP SAN avoids installing or trusting
    // a development certificate on the build machine.
    var directory = Directory.CreateTempSubdirectory("marmotte-sample-cert-");
    try
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var certificatePath = Path.Combine(directory.FullName, "sample.pfx");
        await File.WriteAllBytesAsync(certificatePath, certificate.Export(X509ContentType.Pfx, password), ct);
        var thumbprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);

        AspNetCore.StartOptions Configure(AspNetCore.StartOptions options, PathInfo project) => options with
        {
            Project = project,
            LaunchProfile = "Integration",
            Configuration = configuration,
            NoBuild = true,
            DynamicPorts = true,
            EndpointDiscovery = AspNetCore.EndpointDiscoveryMode.AddressFile,
            Environment = options.Environment
                .SetItem("Kestrel__Certificates__Default__Path", certificatePath)
                .SetItem("Kestrel__Certificates__Default__Password", password)
        };

        // Both applications stay alive throughout the tests. If the second start or
        // any health check/test fails, await using also stops the first application.
        await using var customer = await AspNetCore.Start(o => Configure(o, customerProject),
            workingDirectory: root, cancellationToken: ct);
        await using var billing = await AspNetCore.Start(o => Configure(o, billingProject),
            workingDirectory: root, cancellationToken: ct);

        Console.WriteLine($"Customer API: {customer.HttpsUrl}");
        Console.WriteLine($"Billing API: {billing.HttpsUrl}");

        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, remote, _, errors) =>
                remote is not null
                && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None
                && remote.GetCertHashString(HashAlgorithmName.SHA256) == thumbprint
        });

        await Task.WhenAll(
            customer.WaitForHealthCheck("/health", httpClient: http, cancellationToken: ct),
            billing.WaitForHealthCheck("/health", httpClient: http, cancellationToken: ct));

        await Dotnet.Test(o => o with
        {
            Project = testsProject,
            Configuration = configuration,
            NoBuild = true,
            Environment = o.Environment
                .SetItem("SAMPLE_CUSTOMER_URL", customer.BaseUrl)
                .SetItem("SAMPLE_BILLING_URL", billing.BaseUrl)
                .SetItem("SAMPLE_CERTIFICATE_SHA256", thumbprint)
        }, workingDirectory: root, cancellationToken: ct).ThrowIfNotFailedAsync();
    }
    finally
    {
        directory.Delete(recursive: true);
    }
});

return await RunTarget(args, defaultTarget: "IntegrationTests");

using System.Net.Http.Json;
using Xunit;

namespace Sample.Integration.Tests;

public sealed class ApiTests
{
    // The sample build script starts both APIs before enabling this test.
    [Fact(Explicit = true)]
    public async Task Both_apis_are_reachable_on_distinct_dynamic_https_ports()
    {
        var customer = new Uri(Required("SAMPLE_CUSTOMER_URL"));
        var billing = new Uri(Required("SAMPLE_BILLING_URL"));

        Assert.Equal("https", customer.Scheme);
        Assert.Equal("https", billing.Scheme);
        Assert.NotEqual(customer.Port, billing.Port);

        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false
        });

        var ct = TestContext.Current.CancellationToken;
        var customerResult = await client.GetFromJsonAsync<ApiResponse>(new Uri(customer, "/customers/1"), ct);
        var billingResult = await client.GetFromJsonAsync<ApiResponse>(new Uri(billing, "/invoices/1"), ct);

        Assert.Equal(new ApiResponse(1, "Customer", "Integration"), customerResult);
        Assert.Equal(new ApiResponse(1, "Billing", "Integration"), billingResult);
    }

    private static string Required(string name)
        => Environment.GetEnvironmentVariable(name)
            ?? throw new InvalidOperationException($"Run the sample build.cs first (missing {name}).");

    private sealed record ApiResponse(int Id, string Service, string Environment);
}

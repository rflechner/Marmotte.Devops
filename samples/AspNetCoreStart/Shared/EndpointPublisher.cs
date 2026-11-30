using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Sample;

// No dependency on Marmotte in the application: just a small opt-in startup handshake.
internal static class EndpointPublisher
{
    internal static async Task PublishAsync(WebApplication app)
    {
        var path = Environment.GetEnvironmentVariable("MARMOTTE_ASPNETCORE_ENDPOINTS_FILE");
        if (string.IsNullOrEmpty(path))
            return;

        var addresses = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses
            ?? throw new InvalidOperationException("The server did not expose its listening addresses.");

        // Publish only after StartAsync has completed. Rename atomically in the same directory
        // so the build never sees a partial JSON document.
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(addresses.ToArray()));
        File.Move(temporary, path);
    }
}

using Sample;

var builder = WebApplication.CreateBuilder(args);
await using var app = builder.Build();

app.MapGet("/health", () => Results.Ok());
app.MapGet("/customers/1", () => Results.Ok(new
{
    Id = 1,
    Service = "Customer",
    Environment = app.Environment.EnvironmentName
}));

await app.StartAsync();
await EndpointPublisher.PublishAsync(app);
await app.WaitForShutdownAsync();

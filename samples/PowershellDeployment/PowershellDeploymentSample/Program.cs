const string serviceName = "MarmotteWorker";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Services.AddWindowsService(options => options.ServiceName = serviceName);
builder.Services.AddHealthChecks();

var app = builder.Build();

app.MapGet("/", () => new { service = serviceName, status = "/api/status", health = "/health" });
app.MapHealthChecks("/health");
app.MapGet("/api/status", (IConfiguration configuration) => new
{
    service = serviceName,
    environment = configuration["Deployment:Environment"],
    utc = DateTimeOffset.UtcNow
});

app.Run();

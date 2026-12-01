using Marmotte.Devops.Mcp;
using Marmotte.Devops.Mcp.Knowledge;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);

// Standard output is reserved for MCP messages.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton(KnowledgeStore.LoadEmbedded());
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<HelloWorldTools>()
    .WithTools<KnowledgeTools>();

await builder.Build().RunAsync();

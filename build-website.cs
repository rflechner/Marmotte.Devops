#!/usr/bin/env dotnet
// Builds the website of Marmotte.Devops with Marmotte.Devops, and serves it locally with Kestrel.
// Usage: dotnet run --file build-website.cs [-- [--target Generate|Serve] [--port 8080] [--output DIR]]
// See tools/website/README.md.
#:sdk Microsoft.NET.Sdk.Web
#:property TargetFramework=net11.0
#:property PublishAot=false
#:package Markdig
#:project "src/Marmotte.Devops/Marmotte.Devops.csproj"
#:project "src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj"
#:include "tools/website/WebsiteGenerator.cs"
#:include "tools/website/Highlighter.cs"

using Marmotte.Devops;
using Microsoft.Extensions.FileProviders;
using Spectre.Console;
using static Marmotte.Devops.Build.Targets;

var options = Args.ParseCommandLineArgs(args);
PathInfo root = Runtime.GetScriptDirectory();
PathInfo output = Path.GetFullPath(options.GetStringOrDefault("--output", null) ?? root / "artefacts" / "website");
var port = options.GetIntOrDefault(["--port", "-p"], 8080);

Banner.Show();

Target("Clean", () =>
{
    if (output.IsDirectory)
        Directory.Delete(output, recursive: true);
});

Target("Generate", ["Clean"], () => new WebsiteGenerator(root, output).Generate());

Target("Serve", ["Generate"], Serve);

return await RunTarget(args, defaultTarget: "Generate");

// Serves the generated website on the loopback address until Ctrl+C.
async Task Serve(CancellationToken cancellationToken)
{
    var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
    builder.WebHost.UseKestrel(kestrel => kestrel.ListenLocalhost(port));
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    // RunTarget already turns Ctrl+C into the cancellation of the target: the host must not handle it too.
    builder.Services.AddSingleton<IHostLifetime, TargetLifetime>();

    await using var app = builder.Build();

    var files = new PhysicalFileProvider(output);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = files,
        // Always revalidate, so a page generated again shows up on refresh.
        OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
    });

    await app.StartAsync(cancellationToken);
    AnsiConsole.MarkupLine($"[green]Serving {Markup.Escape(output)} at[/] [link]http://localhost:{port}/[/]");
    AnsiConsole.MarkupLine("[gray]Press Ctrl+C to stop.[/]");

    try
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        // Ctrl+C is the normal way to stop the server.
    }

    await app.StopAsync(CancellationToken.None);
    AnsiConsole.MarkupLine("[gray]Server stopped.[/]");
}

/// <summary>A host lifetime that leaves the console signals to <c>RunTarget</c>.</summary>
sealed class TargetLifetime : IHostLifetime
{
    public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

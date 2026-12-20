#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:property PublishAot=false
#:project "src/Marmotte.Devops/Marmotte.Devops.csproj"
#:project "src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj"
#:project "src/Marmotte.Devops.Deploy/Marmotte.Devops.Deploy.csproj"

using System.Collections.Immutable;
using System.Net.Http.Headers;
using System.Text;
using Marmotte.Devops;
using Marmotte.Devops.Build;
using Marmotte.Devops.VersionControl;
using Marmotte.Devops.ContinuousIntegration;
using Marmotte.Devops.DotnetCli;
using Spectre.Console;
using static Marmotte.Devops.Build.Targets;

const string nugetSource = "https://nuget.pkg.github.com/rflechner/index.json";
const string githubPackagesDownloadUrl = "https://nuget.pkg.github.com/rflechner/download";
const string nugetOrgSource = "https://api.nuget.org/v3/index.json";
const string configuration = "Release";
var properties = ImmutableDictionary<string, string>.Empty;

var versionSuffix = AppVersion.GetVersionSuffixFromBranchName();
var version = AppVersion.GetAppVersion("--version", versionSuffix, useGitTag: true);

if (!string.IsNullOrWhiteSpace(version)) 
    properties = properties.SetItem("Version", version);

PathInfo root = Runtime.GetScriptDirectory();
var solution = root / "Marmotte.Devops.slnx";

PathInfo[] publishedProjects = [
    root / "src" / "Marmotte.Devops.Ai" / "Marmotte.Devops.Ai.csproj",
    root / "src" / "Marmotte.Devops" / "Marmotte.Devops.csproj",
    root / "src" / "Marmotte.Devops.Build" / "Marmotte.Devops.Build.csproj",
    root / "src" / "Marmotte.Devops.Deploy" / "Marmotte.Devops.Deploy.csproj",
    root / "src" / "Marmotte.Deploy.Unix" / "Marmotte.Deploy.Unix.csproj",
    root / "src" / "Marmotte.Devops.Mcp" / "Marmotte.Devops.Mcp.csproj",
    root / "src" / "Marmotte.Devops.PowerShell.Generator" / "Marmotte.Devops.PowerShell.Generator.csproj",
];

var packagesDirectory = root / "artefacts" / "nugets";
var promotedPackagesDirectory = root / "artefacts" / "promoted-nugets";
var knowledgeFile = root / "artefacts" / "mcp" / "knowledge.json";

Banner.Show();

AnsiConsole.MarkupLine($"[blue]Current branch:[/] {Git.CurrentRepository.Branch}");
AnsiConsole.MarkupLine($"[blue]Current tag:[/] {Git.CurrentRepository.LatestTag?.Name}");

Target("Clean", cancellationToken =>
{
    if (packagesDirectory.IsDirectory)
        Directory.Delete(packagesDirectory, recursive: true);
    Directory.CreateDirectory(packagesDirectory);

    return Dotnet.Clean(o => o with
    {
        Project = solution,
        Configuration = configuration,
        Properties = properties,
    }, workingDirectory: root, cancellationToken);
});

Target("Restore", cancellationToken => Dotnet.Restore(o => o with
{
    Project = solution,
    Properties = properties,
}, workingDirectory: root, cancellationToken));

Target("GenerateDocumentation", ["Restore"], cancellationToken =>
{
    List<string> generatorArguments = ["--output", knowledgeFile];
    if (!string.IsNullOrWhiteSpace(version))
        generatorArguments.AddRange(["--version", version]);

    return Dotnet.Run(o => o with
    {
        File = root / "src" / "Marmotte.Devops.Mcp" / "generate-knowledge.cs",
        Configuration = configuration,
        ApplicationArguments = generatorArguments,
    }, workingDirectory: root, cancellationToken);
});

Target("Build", ["Clean", "GenerateDocumentation"], cancellationToken => Dotnet.Build(o => o with
{
    Project = solution,
    Configuration = configuration,
    NoRestore = true,
    Properties = properties.SetItem("McpKnowledgePath", knowledgeFile),
}, workingDirectory: root, cancellationToken));

Target("Test", ["Build"], cancellationToken => Dotnet.Test(o => o with
{
    Solution = solution,
    Configuration = configuration,
    NoBuild = true,
    NoRestore = true,
    // Show live counters, a progress bar or spinner, and the final failure list and results chart.
    NoProgress = false,
    Properties = properties,
}, workingDirectory: root, cancellationToken));

Target("Pack", ["Test"], async cancellationToken =>
{
    foreach (var project in publishedProjects)
    {
        await Dotnet.Pack(o => o with
        {
            Project = project,
            Configuration = configuration,
            NoBuild = true,
            NoRestore = true,
            Output = packagesDirectory,
            Properties = properties,
        }, workingDirectory: root, cancellationToken).ThrowIfNotFailedAsync();    
    }
    
    if (FindPackages().Length == 0)
        throw new InvalidOperationException($"No NuGet packages were produced in {packagesDirectory}.");

    Console.WriteLine($"Packages created in {packagesDirectory}.");
});

Target("Publish", ["Pack"], async cancellationToken =>
{
    var githubToken = GitHubActions.GithubToken;
    if (string.IsNullOrWhiteSpace(githubToken))
        throw new InvalidOperationException("Publishing requires GITHUB_TOKEN with permission to write GitHub Packages.");

    await PushPackages(FindPackages(), nugetSource, githubToken, cancellationToken);
}, when: () => args.Contains("--publish"));

// Copies the packages already published on GitHub Packages, at the exact version given with --version, to nuget.org.
// Nothing is rebuilt: the binaries promoted are the ones that were tested and published.
Target("PromoteNugets", async cancellationToken =>
{
    var promotedVersion = Args.ParseCommandLineArgs(args).GetStringOrDefault("--version", null);
    if (string.IsNullOrWhiteSpace(promotedVersion))
        throw new InvalidOperationException("PromoteNugets requires the version to promote: --version <version>.");

    var githubToken = GitHubActions.GithubToken;
    if (string.IsNullOrWhiteSpace(githubToken))
        throw new InvalidOperationException("PromoteNugets requires GITHUB_TOKEN with permission to read GitHub Packages.");

    var nugetOrgApiKey = Environment.GetEnvironmentVariable("NUGET_ORG_API_KEY");
    if (string.IsNullOrWhiteSpace(nugetOrgApiKey))
        throw new InvalidOperationException("PromoteNugets requires NUGET_ORG_API_KEY with permission to push to nuget.org.");

    if (promotedPackagesDirectory.IsDirectory)
        Directory.Delete(promotedPackagesDirectory, recursive: true);
    Directory.CreateDirectory(promotedPackagesDirectory);

    var actor = GitHubActions.Actor;
    if (string.IsNullOrWhiteSpace(actor))
        throw new InvalidOperationException("PromoteNugets requires GITHUB_ACTOR, the login used to authenticate to GitHub Packages.");

    var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{actor}:{githubToken}"));
    using var http = new HttpClient();
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);

    var downloadedPackages = new List<PathInfo>();
    foreach (var project in publishedProjects)
    {
        // The flat container (PackageBaseAddress) expects the lower-case id and version.
        var id = Path.GetFileNameWithoutExtension(project.Name).ToLowerInvariant();
        var lowerVersion = promotedVersion.ToLowerInvariant();
        var fileName = $"{id}.{lowerVersion}.nupkg";

        AnsiConsole.MarkupLine($"[blue]Downloading[/] {Markup.Escape(fileName)} from GitHub Packages...");
        using var response = await http.GetAsync(
            $"{githubPackagesDownloadUrl}/{id}/{lowerVersion}/{fileName}",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Cannot download {fileName} from GitHub Packages: {(int)response.StatusCode} {response.ReasonPhrase}.");

        var packagePath = promotedPackagesDirectory / fileName;
        await using (var file = File.Create(packagePath))
            await response.Content.CopyToAsync(file, cancellationToken);

        downloadedPackages.Add(packagePath);
    }

    await PushPackages(downloadedPackages, nugetOrgSource, nugetOrgApiKey, cancellationToken);
    AnsiConsole.MarkupLine($"[green]Promoted version {Markup.Escape(promotedVersion)} to nuget.org.[/]");
});

return await RunTarget(args, defaultTarget: "Publish");

PathInfo[] FindPackages() => (packagesDirectory / "*.nupkg").GetChildren()
    .Where(path => path.IsFile && !path.Name.EndsWith(".symbols.nupkg", StringComparison.OrdinalIgnoreCase))
    .ToArray();

async Task PushPackages(IEnumerable<PathInfo> packages, string source, string apiKey, CancellationToken cancellationToken)
{
    // NuGet in .NET 11 reads the API key from the environment, keeping it out of Shell's command log.
    var previousApiKey = Environment.GetEnvironmentVariable("NUGET_API_KEY");
    try
    {
        Environment.SetEnvironmentVariable("NUGET_API_KEY", apiKey);
        (await Dotnet.NuGet.Push(packages, o => o with
        {
            Source = source,
            SkipDuplicate = true,
            NoSymbols = true,
        }, workingDirectory: root, cancellationToken)).ThrowIfNotFailed();
    }
    finally
    {
        Environment.SetEnvironmentVariable("NUGET_API_KEY", previousApiKey);
    }
}

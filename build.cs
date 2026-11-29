#!/usr/bin/env dotnet
#:property PublishAot=false
#:project "src/Marmotte.Devops/Marmotte.Devops.csproj"
#:project "src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj"
#:project "src/Marmotte.Devops.Deploy/Marmotte.Devops.Deploy.csproj"

using System.Collections.Immutable;
using Marmotte.Devops;
using Marmotte.Devops.Build;
using Marmotte.Devops.VersionControl;
using Marmotte.Devops.ContinuousIntegration;
using Marmotte.Devops.DotnetCli;
using Spectre.Console;
using static Marmotte.Devops.Build.Targets;

const string nugetSource = "https://nuget.pkg.github.com/rflechner/index.json";
const string configuration = "Release";
var properties = ImmutableDictionary<string, string>.Empty;

var versionSuffix = AppVersion.GetVersionSuffixFromBranchName();
var version = AppVersion.GetAppVersion("--version", versionSuffix, useGitTag: true);

if (!string.IsNullOrWhiteSpace(version)) 
    properties = properties.SetItem("Version", version);

PathInfo root = Runtime.GetScriptDirectory();
var solution = root / "Marmotte.Devops.slnx";

PathInfo[] publishedProjects = [
    root / "src" / "Marmotte.Devops" / "Marmotte.Devops.csproj",
    root / "src" / "Marmotte.Devops.Build" / "Marmotte.Devops.Build.csproj",
    root / "src" / "Marmotte.Devops.Deploy" / "Marmotte.Devops.Deploy.csproj",
];

var packagesDirectory = root / "artefacts" / "nugets";

AnsiConsole.Write(new FigletText("Marmotte.Devops").Color(Color.Green1));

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

Target("Build", ["Clean", "Restore"], cancellationToken => Dotnet.Build(o => o with
{
    Project = solution,
    Configuration = configuration,
    NoRestore = true,
    Properties = properties,
}, workingDirectory: root, cancellationToken));

Target("Test", ["Build"], cancellationToken => Dotnet.Test(o => o with
{
    Solution = solution,
    Configuration = configuration,
    NoBuild = true,
    NoRestore = true,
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
    
    // NuGet in .NET 11 reads the API key from the environment, keeping it out of Shell's command log.
    var previousApiKey = Environment.GetEnvironmentVariable("NUGET_API_KEY");
    try
    {
        Environment.SetEnvironmentVariable("NUGET_API_KEY", githubToken);
        (await Dotnet.NuGet.Push(FindPackages(), o => o with
        {
            Source = nugetSource,
            SkipDuplicate = true,
            NoSymbols = true,
        }, workingDirectory: root, cancellationToken)).ThrowIfNotFailed();
    }
    finally
    {
        Environment.SetEnvironmentVariable("NUGET_API_KEY", previousApiKey);
    }
}, when: () => args.Contains("--publish"));

return await RunTarget(args, defaultTarget: "Publish");

PathInfo[] FindPackages() => (packagesDirectory / "*.nupkg").GetChildren()
    .Where(path => path.IsFile && !path.Name.EndsWith(".symbols.nupkg", StringComparison.OrdinalIgnoreCase))
    .ToArray();

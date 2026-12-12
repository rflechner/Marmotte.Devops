# Getting started

This guide adds a `build.cs` script to your own .NET repository: it cleans, restores, builds, tests and packs a library, and you run it the same way on your machine and in CI.

## Prerequisites

- **.NET 11 SDK**: the packages target `net11.0`, and `Shell` uses C# union types.
- Any executable invoked by your script must be available on `PATH`, or supplied by path.
- NuGet access for the initial package restore.

## Reference the package

A file-based app references packages with the `#:package` directive. Build scripts use `Marmotte.Devops.Build`, published on [nuget.org](https://www.nuget.org/packages/Marmotte.Devops.Build); it brings the shared `Marmotte.Devops` package with it.

```csharp
#:property TargetFramework=net11.0
#:package Marmotte.Devops.Build@*-*
```

The `TargetFramework` directive sets the framework for `build.cs` even when `Directory.Build.props` defaults to `net10.0` or earlier. Application projects keep their own target frameworks. Run the script with the .NET 11 SDK. If `global.json` pins an older SDK, check `dotnet --version` in the directory where you run the script and adjust SDK selection there.

The project only has preview versions so far: `@*-*` selects the latest version, previews included, while `@*` only selects stable versions. Pin a version, such as `@0.1.3-beta`, for reproducible builds.

If your repository uses central package management, use `#:package Marmotte.Devops.Build` without a version, and declare it in `Directory.Packages.props`:

```xml
<PackageVersion Include="Marmotte.Devops.Build" Version="0.1.3-beta" />
```

Every build is first published to the [GitHub Packages feed](https://nuget.pkg.github.com/rflechner/index.json), then promoted to nuget.org. To use a version that has not been promoted yet, add that feed to your NuGet sources, with credentials: see the [GitHub NuGet registry guide](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry).

## Write a build script

Create a file named `build.cs` at the root of your repository. The example below assumes a library solution named `MyLibrary.slnx` and a packable project at `src/MyLibrary/MyLibrary.csproj`; adjust these paths to match your repository.

```csharp
#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:property PublishAot=false
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops;
using Marmotte.Devops.DotnetCli;
using static Marmotte.Devops.Build.Targets;

const string configuration = "Release";

PathInfo root = Runtime.GetScriptDirectory();
var solution = root / "MyLibrary.slnx";
var project = root / "src" / "MyLibrary" / "MyLibrary.csproj";
var packagesDirectory = root / "artefacts" / "nugets";

Target("Clean", cancellationToken =>
{
    if (packagesDirectory.IsDirectory)
        Directory.Delete(packagesDirectory, recursive: true);
    Directory.CreateDirectory(packagesDirectory);

    return Dotnet.Clean(o => o with
    {
        Project = solution,
        Configuration = configuration,
    }, workingDirectory: root, cancellationToken);
});

Target("Restore", cancellationToken => Dotnet.Restore(o => o with
{
    Project = solution,
}, workingDirectory: root, cancellationToken));

Target("Build", ["Clean", "Restore"], cancellationToken => Dotnet.Build(o => o with
{
    Project = solution,
    Configuration = configuration,
    NoRestore = true,
}, workingDirectory: root, cancellationToken));

Target("Test", ["Build"], cancellationToken => Dotnet.Test(o => o with
{
    Solution = solution,
    Configuration = configuration,
    NoBuild = true,
    NoRestore = true,
}, workingDirectory: root, cancellationToken));

Target("Pack", ["Test"], cancellationToken => Dotnet.Pack(o => o with
{
    Project = project,
    Configuration = configuration,
    NoBuild = true,
    NoRestore = true,
    Output = packagesDirectory,
}, workingDirectory: root, cancellationToken));

return await RunTarget(args, defaultTarget: "Pack");
```

`Runtime.GetScriptDirectory()` anchors paths to the script's location rather than the caller's working directory. The `Dotnet` wrappers use strongly typed options, and each target forwards its cancellation token to the command. Returning the command result directly from the target lets Marmotte detect failures and stop the pipeline automatically.

`Dotnet.Test` passes `--solution`, the option of Microsoft.Testing.Platform. It requires a `global.json` at the root of your repository that selects this test runner:

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

With the VSTest runner, use `Dotnet.TestWithVSTest` instead.

## Display the console banner

Call `Banner.Show()` at the start of a build or deployment script to display a
compact mascot image with a large `Marmotte.Devops` Figlet title on its right:

```csharp
using Marmotte.Devops;

Banner.Show();

// Optional: use a larger image (32 columns by default).
Banner.Show(maxWidth: 48);
```

The simplified mascot keeps its turquoise fur, cream muzzle, white teeth, and
red scarf. A compact pixel resource derived from the transparent PNG is embedded
in the library, so scripts do not need an image file alongside them.
Spectre.Console's [`Canvas`](https://spectreconsole.net/console/widgets/canvas/)
renders it as colored character blocks and scales it to fit the terminal width.
No additional runtime dependency is needed.

The title is vertically centered beside the mascot. When both do not fit side
by side, the title moves below the mascot. Very narrow terminals use a plain-text
title so Figlet lettering is never cut off or split across lines.

When ANSI colors or Unicode are unavailable (including ordinary redirected
output and `NO_COLOR`), the helper uses the ASCII mascot instead. The title is
always printed. The helper is part of the shared `Marmotte.Devops` package,
available to both Build and Deploy scripts. It only prints when explicitly called.

## Run it

```sh
dotnet run --file build.cs                              # Clean, Restore, Build, Test, Pack
dotnet run --file build.cs -- --target Build            # Clean, Restore, Build
dotnet run --file build.cs -- --target Test             # Clean, Restore, Build, Test
dotnet run --file build.cs -- --target Test --no-deps   # Test only, to debug it after a build
dotnet run --file build.cs -- --plan                    # print the plan without running targets
```

Packages are written to `artefacts/nugets`. Each target must succeed before the next one runs, and the script returns `1` on the first failure.

## Run it in CI

CI runs the same script, after checking out the repository and installing the SDK. The YAML only connects the runner to your build logic:

```yaml
# GitHub Actions
steps:
  - uses: actions/checkout@v7.0.1
  - uses: actions/setup-dotnet@v6.1.0
    with:
      dotnet-version: '11.0.x'
  - run: dotnet run --file build.cs
```

```yaml
# Azure Pipelines
steps:
  - task: UseDotNet@2
    inputs:
      version: '11.0.x'
  - script: dotnet run --file build.cs
```

Triggers, runners, secrets and publishing integrations stay in the CI configuration. See the [GitHub Actions](github-actions.md) and [Azure Pipelines](azure-pipelines.md) guides for secrets, variables and Git history.

## Next steps

- Connect your coding agent to the documentation: [MCP for coding agents](mcp.md).
- Add conditional targets and inspect the plan: [Targets](targets.md).
- Run other tools and handle their results: [Running commands](running-commands.md).
- Read options such as `--version` or `--publish`: [Command-line arguments](command-line-arguments.md).
- See a complete script: the repository's own [build.cs](../build.cs) adds Git metadata, versioning, several packages, and publishing to GitHub Packages and nuget.org. It references the local projects to bootstrap Marmotte itself; your scripts use the NuGet package instead.

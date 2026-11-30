# Marmotte.Devops

![Marmotte.Devops: the turquoise mascot at a laptop with separate Build and Deploy workflows above a wooden sign](docs/images/marmotte-devops-banner.png)

A minimalist C# toolkit for scripting builds and deployments with .NET file-based apps.

Marmotte.Devops is the repository and solution name. Build and Deploy have separate responsibilities: **Build** compiles, tests, and packages applications; **Deploy** handles remote execution and delivery to target machines.

Write your automation as C# files, compose paths with `/`, find files with globs, and run commands with explicit results. Steps follow normal C# control flow: variables, functions, loops, and pattern matching.

## Build and Deploy

| Component | Responsibility | Entry point |
| --- | --- | --- |
| [Marmotte.Devops.Build](src/Marmotte.Devops.Build) | Build orchestration, .NET CLI commands, paths, processes, Git, and CI variables. | [build.cs](build.cs) and the [build scripting guide](#write-a-build-script). |
| [Marmotte.Devops.Deploy](src/Marmotte.Devops.Deploy) | Shared deployment project, currently a scaffold. | Deployment APIs are still being developed. |
| [Marmotte.Deploy.Windows](src/Marmotte.Deploy.Windows) | Experimental Windows deployment through PowerShell Remoting / WinRM. | [deploy.cs](deploy.cs) and the [Windows remoting guide](docs/windows-remoting-poc.md). |
| SSH deployment script | Experimental cross-platform remote commands and file transfers using OpenSSH and Marmotte.Devops.Build's process helpers. | [deploy-ssh.cs](deploy-ssh.cs) and the [SSH deployment guide](docs/ssh-deploy.md). |

The solution is [Marmotte.Devops.slnx](Marmotte.Devops.slnx). The build library and its NuGet package are named `Marmotte.Devops.Build`. Shared APIs live in `Marmotte.Devops`.

## Project status

> **Experimental proof of concept — not production-ready.**
> The API is still evolving and may change without compatibility guarantees.

<img src="docs/images/references/experimental-proof-of-concept.png" alt="The Marmotte mascot experimenting beside an Experimental Proof of Concept sign" width="320" />

The `Marmotte.Devops.Build` library currently provides the following building blocks:

| API | Purpose |
| --- | --- |
| `GitHubActions` | Read GitHub Actions and runner variables with IDE completion. |
| `PathInfo` | Compose paths, check files and directories, and enumerate glob matches. |
| `Shell` | Run an executable synchronously, with separate arguments and an optional working directory. |
| `Dotnet` | Call the .NET CLI through small wrappers such as `Build`, `Test`, and `Pack`. |
| `Git` | Read the branch, commits and tags of a repository, then stage, commit and tag, with LibGit2Sharp. |
| `AzureDevOps` | Read predefined Azure Pipelines variables with IDE completion. |
| `Targets` | Declare named targets with dependencies and conditions, then run one from the command line. |

Targets are optional: a script can also run its steps with plain C# control flow. Targets run one after another; there is no parallel execution or incremental build engine.

## Prerequisites

- **.NET 11 SDK**: the projects currently target `net11.0`, and `Shell` uses C# union types.
- Any executable invoked by your script must be available on `PATH`, or supplied by path.
- NuGet access for the initial dependency restore.

[Directory.Build.props](Directory.Build.props) defines the target framework and language version. [global.json](global.json) selects Microsoft.Testing.Platform for tests; it does not pin an SDK version.

## Build Marmotte.Devops and publish Marmotte.Devops.Build

From the repository root:

```sh
dotnet run --file build.cs
```

The checked-in [build.cs](build.cs) references the local Marmotte.Devops, Marmotte.Devops.Build and Marmotte.Devops.Deploy projects through `#:project`, so it does not depend on an already published Marmotte.Devops.Build package. It declares the `Clean`, `Restore`, `Build`, `Test`, `Pack` and `Publish` targets, and runs `Publish` with its dependencies by default: it cleans, restores and builds the solution in Release, runs the tests, then packs the library into `artefacts/nugets`. Each target must succeed before the next one runs. The `Clean` target recreates the package output directory to avoid publishing stale packages. `Publish` only pushes packages when `--publish` is given; otherwise it is skipped.

To run a single target with its dependencies, pass its name:

```sh
dotnet run --file build.cs -- --target Build
```

To print the dependency tree and execution order without running anything, add `--plan`:

```sh
dotnet run --file build.cs -- --plan
```

To also publish to `https://nuget.pkg.github.com/rflechner/index.json`, set `GITHUB_TOKEN` in your environment, then run:

```sh
dotnet run --file build.cs -- --publish
```

For local publishing, use a GitHub personal access token (classic) with `write:packages`. In GitHub Actions, expose `${{ secrets.GITHUB_TOKEN }}` as the `GITHUB_TOKEN` environment variable and grant the job `packages: write` (and `contents: read` for checkout). See [GitHub's NuGet registry documentation](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry).

The script passes the token through `NUGET_API_KEY`, supported by the NuGet CLI in .NET 11, without adding it to command arguments, logs or configuration files. See [NuGet API key environment variables](https://learn.microsoft.com/en-us/nuget/reference/nuget-config-file#apikeys).

The script reads the version from `GitHubActions.RefName` when `GitHubActions.RefType` is `tag`, removing an optional leading `v`. Otherwise, the version defaults to [Directory.Build.props](Directory.Build.props). An explicit `--version` takes precedence over both for the build and package:

```sh
dotnet run --file build.cs -- --publish --version 0.1.1
```

Omit `--publish` to validate and pack that version locally. Publishing requires `GITHUB_TOKEN`; existing package versions are skipped with `--skip-duplicate`, so increment the version to release changes. The package's repository metadata links it to `rflechner/Marmotte.Devops` on GitHub. The script builds and tests the solution, then packs and publishes only `Marmotte.Devops.Build`; the shared `Marmotte.Devops` dependency and deployment projects are not published by this workflow. The shared package must also be available in the NuGet feed before consumers can restore `Marmotte.Devops.Build`.

### Publish from a Git tag

The [Publish NuGet package workflow](.github/workflows/publish-nuget.yml) runs when a new tag is pushed. It installs .NET 11 and runs `dotnet run --file build.cs -- --publish`; `build.cs` reads the tag directly through Marmotte.Devops.Build's `GitHubActions` helper. For example, `v0.1.1` and `0.1.1` both publish version `0.1.1`, while `v0.2.0-preview.1` publishes `0.2.0-preview.1`. Tags must contain a valid NuGet version; invalid versions fail the build instead of publishing the default version. Updating or deleting an existing tag does not publish a package.

The workflow uses the automatic `GITHUB_TOKEN` with `contents: read` and `packages: write`; no personal access token secret is needed. Create the tag on a commit containing the workflow and updated build script, then push it:

```sh
git tag v0.1.1
git push origin v0.1.1
```

## Write a build script

Create a file named `build.cs` at the root of your own .NET repository. The example below assumes a library solution named `MyLibrary.slnx` and a packable project at `src/MyLibrary/MyLibrary.csproj`; adjust these paths to match your repository.

The script uses the `Marmotte.Devops.Build` NuGet package rather than project references to this repository. Once the package and its dependencies are published, configure your NuGet sources to include the [GitHub Packages feed](https://nuget.pkg.github.com/rflechner/index.json) (and credentials if required). See the [GitHub NuGet registry guide](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry).

`@*` selects the latest stable package version. Pin a published version for reproducible builds. If your repository uses central package management, use `#:package Marmotte.Devops.Build` instead and declare its version in `Directory.Packages.props`.

```csharp
#!/usr/bin/env dotnet
#:property PublishAot=false
#:package Marmotte.Devops.Build@*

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

Run the script with the .NET 11 SDK:

```sh
dotnet run --file build.cs                    # Clean, Restore, Build, Test, Pack
dotnet run --file build.cs -- --target Build  # Clean, Restore, Build
dotnet run --file build.cs -- --target Test   # Clean, Restore, Build, Test
dotnet run --file build.cs -- --plan          # print the plan without running targets
```

`Runtime.GetScriptDirectory()` anchors paths to the script's location rather than the caller's working directory. The `Dotnet` wrappers use strongly typed options, and each target forwards its cancellation token to the command. Returning the command result directly from the target lets Marmotte detect failures and stop the pipeline automatically. Packages are written to `artefacts/nugets`.

The repository's own [build.cs](build.cs) extends this pattern with Git and CI metadata, version overrides, package validation and conditional publishing. It references the local projects to bootstrap Marmotte itself; consumer scripts use the NuGet package instead.

## Declare targets

Use `Target` to name a step, declare its dependencies and provide its action. `RunTarget` selects the entry point and resolves the dependency graph. The example above runs `Pack` by default.

For a conditional target, add the following before the call to `RunTarget`:

```csharp
Target("ListPackages", ["Pack"], () =>
{
    foreach (var package in (packagesDirectory / "*.nupkg").GetChildren())
        Console.WriteLine(package);
}, when: () => args.Contains("--list-packages"));
```

Select it with `dotnet run --file build.cs -- --target ListPackages --list-packages`. Without `--list-packages`, its dependencies still run, but its action is skipped.

`--plan` prints the dependency tree of the selected target, marks targets that have a `when` condition, and lists the execution order. For the default `Pack` target:

```text
Pack
└── Test
    └── Build
        ├── Clean
        └── Restore
Execution order: Clean, Restore, Build, Test, Pack
```

A target shared by several targets appears under each of them in the tree, but runs once.

| Feature | Behavior |
| --- | --- |
| Dependencies | Named by target, in any case, and declared in any order. They run depth first, in the order given, before the target. A target reached through several paths runs once. |
| Actions | Synchronous (`Action`) or asynchronous (`Func<Task>`), with or without the build `CancellationToken` as parameter. An action fails the build by throwing. A lambda returning `ShellExecuteResult` or `Task<ShellExecuteResult>` fails the build when the command fails or cannot start. A target without an action only groups its dependencies. |
| `when` | Evaluated right before the target runs, after its dependencies. When it returns `false`, the target is skipped, but its dependencies still run. |
| `RunTarget(args, defaultTarget, cancellationToken)` | Runs the target named by `--target <name>` (case-insensitive), or `defaultTarget`. With `--plan`, prints the plan instead of running it. Other arguments are ignored. Returns `0` on success and `1` on failure, cancellation or unknown target, ready to `return await` from the script. The optional `cancellationToken` is passed to the actions that take one; canceling it stops the running target and skips the remaining ones. |

Before running anything, or printing the plan, `RunTarget` checks every declared target, not only the selected one. It reports duplicate names (ignoring case), dependencies on undeclared targets and dependency cycles together, then returns `1`:

```text
Invalid targets:
  - Target Deploy depends on unknown target Tset.
  - Dependency cycle: Build -> Test -> Build.
```

Once the build has started, the first failure stops it and prints the exception.

Press Ctrl+C to cancel a running build: `RunTarget(args, defaultTarget)` cancels the token passed to the actions, so commands started with it are killed, the remaining targets are skipped, and the script returns `1`. `SIGTERM`, sent by CI runners when a job is canceled, does the same. Press Ctrl+C again to terminate the script at once. Pass the token to the commands, as in `cancellationToken => Dotnet.Test(cancellationToken: cancellationToken)`, so they stop with the build.

## Read GitHub Actions variables

In a file-based build script, reference the build package and type `GitHubActions.` to browse workflow variables or `GitHubActions.Runner.` for runner details.

```csharp
#!/usr/bin/env dotnet
#:package Marmotte.Devops.Build@*

using Marmotte.Devops.ContinuousIntegration;

if (GitHubActions.IsRunning)
    Console.WriteLine($"{GitHubActions.Repository} run #{GitHubActions.RunNumber} on {GitHubActions.Runner.OS}");

if (GitHubActions.HeadRef is { Length: > 0 } source && GitHubActions.BaseRef is { Length: > 0 } target)
    Console.WriteLine($"Validating {source} into {target}");
```

Each string property reads the current environment value and returns `null` if the variable is absent. `IsRunning` checks `GITHUB_ACTIONS`. Use `GitHubActions.GetVariable("BUILD_CONFIGURATION")` for a custom name exported through the workflow's `env`. The [GitHub Actions variables reference](https://docs.github.com/en/actions/reference/workflows-and-actions/variables#default-environment-variables) lists the defaults and when they are available.

## Paths and globs

```csharp
PathInfo root = PathInfo.CurrentDirectory;
PathInfo source = root / "src";
PathInfo project = source / "Marmotte.Devops.Build" / "Marmotte.Devops.Build.csproj";

Console.WriteLine(project.IsFile);

foreach (var file in (source / "**" / "*.cs").GetChildren())
    Console.WriteLine(file);
```

`PathInfo` converts implicitly to and from `string`. It normalizes the platform's alternate directory separator and trims a trailing separator, preserving filesystem roots. `/` puts the right-hand path inside the left-hand one: a leading separator only separates them, so `root / "/**"` is `root/**` on every platform, not the root of the drive. A right-hand path with a drive or a share, such as `C:pp`, cannot be inside another path: `/` throws an `ArgumentException`.

| Pattern | Matches |
| --- | --- |
| `src / "*.cs"` | C# files directly under `src`. |
| `src / "?est.cs"` | Names with exactly one character before `est.cs`. |
| `src / "*" / "*.csproj"` | Project files one directory below `src`. |
| `src / "**" / "*.cs"` | C# files at any depth under `src`, including directly inside it. |
| `src / "**"` | All descendant files and directories. |

Here, `src` represents a `PathInfo` variable. `GetChildren()` enumerates lazily, returns direct children for an ordinary directory, and returns no entries for a file or a missing path. Results include files and directories where the pattern permits, include hidden entries, and have no guaranteed order. Relative patterns produce relative paths. Wildcard matching uses the platform's default case sensitivity.

## Run commands

```csharp
var version = await Shell.Execute("dotnet", "--version");

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
var build = await Shell.Execute(
    "dotnet",
    ["build", "My Project.csproj", "--configuration", "Release"],
    workingDirectory: PathInfo.CurrentDirectory / "src",
    cancellationToken: timeout.Token);
```

Each argument is passed separately, so a path containing spaces remains one argument. `Shell.Execute` starts the executable directly: shell operators such as `|`, `&&`, and `>` are not interpreted. Standard output and standard error are captured in the result (`StandardOutput` and `ErrorOutput`), not written to the console.

Both `Shell` and `Dotnet` return `Shell.ShellExecuteResult`. Inspect its `.Value` with pattern matching:

| Result | Meaning |
| --- | --- |
| `ShellExecuteSuccess` | The process exited with code `0`. |
| `ShellExecuteFailure` | The process exited with a non-zero `ExitCode`. |
| `ShellExecuteNotStarted` | The process could not start; `Command` and `Reason` describe the problem. This also covers a missing working directory. |

The returned task completes when the process exits. When the `cancellationToken` is canceled, the process and its child processes are killed and the task throws an `OperationCanceledException`; use a `CancellationTokenSource` with a delay for a timeout.

## Use the .NET CLI

```csharp
using Marmotte.Devops.DotnetCli;

var build = await Dotnet.Build(o => o with { Configuration = "Release" });
var pack = await Dotnet.Pack(o => o with { Configuration = "Release", Output = "artifacts" });
var tools = await Dotnet.Tool.Restore();
var info = await Dotnet.Execute("--info");
```

These are independent examples; handle each result when composing a pipeline. Like every method of the API that runs a command, the wrappers are asynchronous even though their names have no `Async` suffix: `await` them, or return them from a target lambda, as in `() => Dotnet.Build()`. A call that is neither awaited nor returned, such as `() => { Dotnet.Build(); }`, starts the command without waiting for it, and the compiler does not warn about it. Wrappers accept typed options, an optional `workingDirectory` and an optional `cancellationToken`; commands with required arguments take them before the options callback. Unset options use the installed .NET CLI's defaults. Use `AdditionalArguments` for options without a dedicated property, or `Dotnet.Execute` for raw commands and global options. See the [Dotnet API](src/Marmotte.Devops/DotnetCli) for the wrappers and the [generator guide](tools/generate-dotnet/README.md) for how they are maintained.

## Read and update the Git repository

`Git` uses [LibGit2Sharp](https://github.com/libgit2/libgit2sharp), so it does not need the `git` executable. In a file-based build script, reference the build package:

```csharp
#!/usr/bin/env dotnet
#:package Marmotte.Devops.Build@*

using Marmotte.Devops;
using Marmotte.Devops.VersionControl;

using var git = Git.Open(PathInfo.CurrentDirectory);

Console.WriteLine($"{git.Branch ?? "detached HEAD"} at {git.Head.ShortSha} ({git.Describe()})");

if (git.LatestTag is { } tag)
    Console.WriteLine($"Latest tag: {tag.Name}");

if (git.IsDirty)
{
    git.StageAll();
    git.Commit("chore: update generated files");
}

git.CreateTag("v1.2.3", message: "Release 1.2.3");
```

For centrally managed package versions, use the unversioned package directive and declare the version in `Directory.Packages.props`, as described in the build scripting guide.

Open the repository once and dispose it at the end of the script. Properties read the repository on each access, so they reflect the commits and tags created in the meantime.

| Member | Behavior |
| --- | --- |
| `Git.Open(path)` | Opens the repository containing `path`, or the current directory, searching parent directories. Fails outside a repository. |
| `RootDirectory` | The root of the working directory. |
| `Branch` | The checked-out branch, or `null` when HEAD is detached, as in many CI builds of tags and pull requests. |
| `Head` | The HEAD commit: `Sha`, `ShortSha`, `Message`, `MessageShort`, author and date. Fails before the first commit. |
| `IsDirty` | `true` when staged, modified or untracked files differ from HEAD. Ignored files do not count. |
| `Tags`, `TagsAtHead` | All tags, or the tags on HEAD, sorted by name. A tag's `Sha` is the commit it points to, even for an annotated tag. |
| `LatestTag` | The tag on the closest commit reachable from HEAD, or `null`. When several tags share that commit, the first by name wins. |
| `Describe()` | Like `git describe --tags`: `v1.2.3`, `v1.2.3-4-gabc1234`, or the short commit identifier when no tag is reachable. |
| `Stage(paths)`, `StageAll()` | Like `git add`, including deleted files. Paths are relative to `RootDirectory` or absolute, and accept patterns such as `src/*.cs`. |
| `Commit(message, author)` | Commits the staged changes and returns the new HEAD. Without `author`, uses `user.name` and `user.email` from the Git configuration. Fails when nothing is staged. |
| `CreateTag(name, message, tagger)` | Tags HEAD: a lightweight tag without `message`, an annotated tag with it. Fails when the tag already exists. |
| `Repository` | The LibGit2Sharp `Repository`, for anything else. |

CI runners usually have no Git identity: pass one, such as `git.Commit("chore: bump version", new GitIdentity("Build Bot", "bot@example.com"))`. By default, `actions/checkout` fetches a single commit without tags; set `fetch-depth: 0` so `LatestTag` and `Describe()` can find them.

Pushing and fetching are not wrapped: they need credentials, and LibGit2Sharp does not support SSH remotes. Run the Git CLI instead:

```csharp
(await Shell.Execute("git", ["push", "origin", "v1.2.3"], workingDirectory: git.RootDirectory)).ThrowIfNotFailed();
```

## Read Azure Pipelines variables

Reference the build package in a file-based build script and type `AzureDevOps.Build.` in your IDE to browse build variables. The groups follow Azure Pipelines naming, including `Agent`, `System.PullRequest`, and `Release`.

```csharp
#!/usr/bin/env dotnet
#:package Marmotte.Devops.Build@*

using Marmotte.Devops.ContinuousIntegration;

if (AzureDevOps.IsRunning)
    Console.WriteLine($"Build {AzureDevOps.Build.BuildNumber} on {AzureDevOps.Build.SourceBranch}");

if (AzureDevOps.System.PullRequest.TargetBranch is { } target)
    Console.WriteLine($"Validating a pull request into {target}");
```

Each property reads a nullable string from the current process environment. A local run or a job outside a variable's scope gets `null` when the variable is absent. For names that depend on your pipeline, use `AzureDevOps.GetVariable("resources.pipeline.upstream.runID")` with your resource alias.

To read `AzureDevOps.System.AccessToken` in a YAML step, explicitly map `SYSTEM_ACCESSTOKEN: $(System.AccessToken)` under the step's `env`. See the [predefined build variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/build/variables?view=azure-devops), [classic release variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/release/variables?view=azure-devops), and [pipeline resource variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/yaml-schema/resources-pipelines-pipeline?view=azure-pipelines).

## Deploy

Deployment is a separate part of Marmotte.Devops. The current examples validate remote connectivity and file access; they do not yet implement a complete application deployment or rollback workflow.

| Transport | Script | Guide |
| --- | --- | --- |
| OpenSSH (`ssh` / `scp`) on Windows, Linux, and macOS | [deploy-ssh.cs](deploy-ssh.cs) | [SSH setup and smoke test](docs/ssh-deploy.md) |
| PowerShell Remoting / WinRM from Windows | [deploy.cs](deploy.cs), using `Marmotte.Deploy.Windows` | [Windows remoting setup and smoke test](docs/windows-remoting-poc.md) |

Follow the relevant guide to configure a target before running a deployment script. These smoke tests are independent of `build.cs` and are not run by the normal build, test, or package workflow.

## Build and test the solution

From the repository root:

```sh
dotnet restore Marmotte.Devops.slnx
dotnet build Marmotte.Devops.slnx --configuration Release --no-restore
dotnet test --solution Marmotte.Devops.slnx --configuration Release --no-build --no-restore
```

The tests cover path composition and normalization, glob matching, process results, argument handling, working directories, .NET command execution, and Git operations on temporary repositories. Some process tests intentionally invoke failing commands, so their console output includes expected errors. Two tests use the Unix `test` executable and are skipped on Windows.

## Mascot and license

Marmotte.Devops shares the turquoise mascot and red scarf used by [Marmotte.ChatUi](https://github.com/rflechner/Marmotte.ChatUi). Its banner shows the mascot at a laptop with separate Build and Deploy workflows above the Marmotte.Devops sign. A matching [logo](docs/images/marmotte-devops-logo.png) is available for reuse. All images are stored locally; see [image provenance](docs/images/README.md).

Licensed under the [BSD 3-Clause License](LICENSE).

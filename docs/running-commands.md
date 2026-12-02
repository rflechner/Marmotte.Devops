# Running commands

`Shell` runs any executable, and `Dotnet` wraps the .NET CLI with typed options. Both are asynchronous: `await` them, or return them from a target lambda.

## Run an executable

```csharp
using Marmotte.Devops;

var version = await Shell.Execute("dotnet", "--version");

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
var build = await Shell.Execute(
    "dotnet",
    ["build", "My Project.csproj", "--configuration", "Release"],
    workingDirectory: PathInfo.CurrentDirectory / "src",
    cancellationToken: timeout.Token);
```

Each argument is passed separately, so a path containing spaces remains one argument. `Shell.Execute` starts the executable directly: shell operators such as `|`, `&&`, and `>` are not interpreted. Standard output and standard error are captured in the result (`StandardOutput` and `ErrorOutput`). They are not written to the console unless you pass `forwardOutput: true`, which writes them as they arrive and still captures them:

```csharp
var install = await Shell.Execute("npm", ["install"], forwardOutput: true);
```

The returned task completes when the process exits. When the `cancellationToken` is canceled, the process and its child processes are killed and the task throws an `OperationCanceledException`; use a `CancellationTokenSource` with a delay for a timeout.

## Handle the result

`Shell.Execute` and the `Dotnet` wrappers return a `Shell.ShellExecuteResult`, a union of three cases. Inspect it with pattern matching:

```csharp
switch (await Shell.Execute("git", "--version"))
{
    case Shell.ShellExecuteSuccess success:
        Console.WriteLine(success.StandardOutput);
        break;
    case Shell.ShellExecuteFailure failure:
        Console.Error.WriteLine($"git failed with exit code {failure.ExitCode}: {failure.ErrorOutput}");
        break;
    case Shell.ShellExecuteNotStarted notStarted:
        Console.Error.WriteLine($"{notStarted.Command} did not start: {notStarted.Reason}");
        break;
}
```

| Result | Meaning |
| --- | --- |
| `ShellExecuteSuccess` | The process exited with code `0`. |
| `ShellExecuteFailure` | The process exited with a non-zero `ExitCode`. |
| `ShellExecuteNotStarted` | The process could not start; `Command` and `Reason` describe the problem. This also covers a missing working directory. |

When a failure should stop the script, `ThrowIfNotFailed()` throws an `InvalidOperationException` for a failure or a process that did not start. `ThrowIfNotFailedAsync()` does the same on the task:

```csharp
(await Shell.Execute("git", ["push", "origin", "v1.2.3"])).ThrowIfNotFailed();
await Dotnet.Build().ThrowIfNotFailedAsync();
```

A [target](targets.md) whose action returns the result does this check for you.

## Interactive processes

`Shell.ExecuteInteractive` forwards the output of the process to the console as it arrives, and lets you answer prompts through its standard input. The callback receives chunks of standard output and standard error, including prompts without a newline, and returns what to do:

```csharp
var exitCode = await Shell.ExecuteInteractive("my-installer", ["--setup"], output =>
{
    if (output.Contains("Continue? [y/N]"))
        return new Shell.InputTextOnExecuteInteractiveOutput("y\n");

    return new Shell.DoNothingOnExecuteInteractiveOutput();
});
```

It returns the exit code of the process. Unlike `Execute`, it throws when the process cannot start or when the working directory does not exist.

## Use the .NET CLI

```csharp
using Marmotte.Devops.DotnetCli;

var build = await Dotnet.Build(o => o with { Configuration = "Release" });
var pack = await Dotnet.Pack(o => o with { Configuration = "Release", Output = "artifacts" });
var tools = await Dotnet.Tool.Restore();
var info = await Dotnet.Execute("--info");
```

These are independent examples; handle each result when composing a pipeline.

The `Dotnet` wrappers forward the output of the command to the console as it arrives, so a failed build shows its errors and warnings. Commands forwarded through `Shell` flush stdout and stderr after each chunk, including partial lines; the test progress display flushes complete output lines and counter changes. The output is also captured in the result, as with `Shell.Execute`.

Like every method of the API that runs a command, the wrappers are asynchronous even though their names have no `Async` suffix: `await` them, or return them from a target lambda, as in `() => Dotnet.Build()`. A call that is neither awaited nor returned, such as `() => { Dotnet.Build(); }`, starts the command without waiting for it, and the compiler does not warn about it.

Wrappers accept typed options, an optional `workingDirectory` and an optional `cancellationToken`; commands with required arguments take them before the options callback, such as `Dotnet.NuGet.Push(packages, o => o with { Source = source })`. Unset options use the installed .NET CLI's defaults. Commands that accept MSBuild properties take them with `Properties`:

```csharp
using System.Collections.Immutable;

var properties = ImmutableDictionary<string, string>.Empty.SetItem("Version", "1.2.3");
await Dotnet.Build(o => o with { Configuration = "Release", Properties = properties });
```

Use `AdditionalArguments` for options without a dedicated property, or `Dotnet.Execute` for raw commands and global options. See the [Dotnet API](../src/Marmotte.Devops/DotnetCli) for the wrappers and the [generator guide](../tools/generate-dotnet/README.md) for how they are maintained.

### Publish a container without a Dockerfile

For a complete script that builds an image, runs it with Docker, and publishes it to a local Harbor registry,
see [Docker images and Harbor](docker.md).

`Dotnet.PublishContainer` runs `dotnet publish /t:PublishContainer` with the same `PublishOptions`
as `Dotnet.Publish`. It also sets `EnableSdkContainerSupport=true`, including for console applications.
Container publishing is built into .NET SDK 8.0.200 and later; no additional NuGet package is needed.

```csharp
await Dotnet.PublishContainer(o => o with
{
    Project = root / "src" / "My.Api" / "My.Api.csproj",
    Configuration = "Release",
    Os = "linux",
    Arch = "x64",
    ContainerRepository = "my-api",
    ContainerImageTags = ["1.2.3", "latest"],
});
```

By default, the SDK loads the image into a running local Docker or Podman daemon.
Set `LocalRegistry = "Podman"` to choose Podman explicitly. Set `ContainerImageTag` for a single tag
or `ContainerImageTags` for several; the helper handles the MSBuild list quoting.
Unset options retain the project or SDK defaults, including the base image and target platform.
Use `Runtime = "linux-arm64"`, or `Os` and `Arch` as above, to select a deployment platform explicitly.

To push directly to a registry, set `ContainerRegistry` and include the namespace in `ContainerRepository`:

```csharp
await Dotnet.PublishContainer(o => o with
{
    Project = root / "src" / "My.Api" / "My.Api.csproj",
    Runtime = "linux-x64",
    ContainerRegistry = "ghcr.io",
    ContainerRepository = "my-team/my-api",
    ContainerImageTag = "1.2.3",
});
```

Authenticate to that registry beforehand, for example with `docker login ghcr.io`; the SDK uses the configured
registry credentials. A direct registry push does not require a local daemon.

To export an archive instead, set `ContainerArchiveOutputPath`. This also works without a daemon:

```csharp
await Dotnet.PublishContainer(o => o with
{
    Project = root / "src" / "My.Api" / "My.Api.csproj",
    Runtime = "linux-x64",
    ContainerRepository = "my-api",
    ContainerArchiveOutputPath = root / "artefacts" / "my-api.tar.gz",
});
```

`ContainerBaseImage` overrides the base image; `ContainerFamily` selects a variant such as `alpine` when
the SDK chooses the base image. Other MSBuild settings remain available through `WithProperty` or `Properties`.
Explicitly set typed container options override matching keys in `Properties`, ignoring case; `AdditionalArguments`
are still appended afterward. Ordinary `Dotnet.Publish` does not enable container publishing on its own.
Both methods return the usual `ShellExecuteResult` and support `workingDirectory` and `cancellationToken`.

See Microsoft's [container publishing guide](https://learn.microsoft.com/en-us/dotnet/core/containers/sdk-publish)
and [container configuration reference](https://learn.microsoft.com/en-us/dotnet/core/containers/publish-configuration).

### Follow test progress

`Dotnet.Test` shows live passed, failed, skipped, and running counts. In an interactive terminal it displays
a progress bar when the discovered total is known, or a spinner while discovering tests and whenever that
total becomes unknown. After execution it lists every failed test with its error and displays a Spectre.Console
bar chart of the final results. Interrupted runs are labeled as partial results.

```csharp
await Dotnet.Test(o => o with { Solution = root / "App.slnx" });
```

This integration requires the .NET 11 SDK or later, Microsoft.Testing.Platform **2.5.x or a later 2.x release**
in every test application, and writable test output directories. It first runs `--list-tests json` with the same
selection and filters, then runs the built tests once with `--no-build`. A temporary MTP extension manifest in
each test output directory loads the embedded reporter; manifests and event files are removed after the run,
including on failure or cancellation. The extracted reporter assembly is cached in the system temporary directory.
No project files or package references are changed. Dynamic extension loading also enables any existing MTP
extension manifests in those directories.

Counts come from structured test events, independent of the console language and verbosity. Results are grouped
by assembly, architecture, test identifier, and display name; a retry replaces the previous result. If execution introduces
test identifiers that were absent from discovery, such as lazily enumerated theory cases, the total becomes
unknown and the display switches to a spinner. A percentage measures completed cases, not elapsed time.

Redirected output and CI runs print a plain progress line whenever the counters change, flushing it immediately,
and keep the final result summary and chart without animation. Standard output, standard error, and the test
process exit code remain available in the returned `ShellExecuteResult`. Unsupported hosts
or unavailable discovery fall back to the normal CLI run with an explanatory message. `TestWithVSTest`
streams and flushes the runner's text output without the structured counters.

Set `NoProgress = true` to skip this integration, its discovery pass, and its final chart. Discovery and help
commands also bypass it. To receive snapshots in another interface, set `OnProgress`; callbacks are serialized
and should return quickly without throwing:

```csharp
await Dotnet.Test(o => o with
{
    Project = root / "Tests.csproj",
    OnProgress = progress => UpdateDashboard(progress.Passed, progress.Failed, progress.Total),
});
```

### Build with the MSBuild of Visual Studio

Some projects cannot be built by `dotnet build` or `dotnet msbuild`, because their targets or tasks only ship with Visual Studio and run on .NET Framework. The legacy SQL Server Database Projects (`.sqlproj`) of SSDT are the most common case. `VisualStudio.MSBuild` finds the `MSBuild.exe` of the latest Visual Studio or Build Tools installation with [vswhere](https://github.com/microsoft/vswhere), then runs it with the options of `Dotnet.MSBuild`:

```csharp
using Marmotte.Devops.DotnetCli;

await VisualStudio.MSBuild(o => o with
{
    Project = root / "Database" / "Database.sqlproj",
    Targets = ["Build"],
    Restore = true,
}.WithProperty("Configuration", "Release")).ThrowIfNotFailedAsync();
```

It works on Windows only, and the machine needs Visual Studio or the [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/) with the workloads that the project requires: for a `.sqlproj`, the "Data storage and processing" workload (`Microsoft.VisualStudio.Workload.DataBuildTools` for the Build Tools). When no `MSBuild.exe` is found, the result is a `ShellExecuteNotStarted` that explains it. `VisualStudio.FindMSBuild()` returns the path of `MSBuild.exe`, or `null`, to check it first.

A solution that contains such a project also fails with `dotnet build`. Either build the whole solution with `VisualStudio.MSBuild`, or build the other projects with `Dotnet.Build` and only the legacy project with `VisualStudio.MSBuild`. When possible, migrating a `.sqlproj` to the [Microsoft.Build.Sql](https://learn.microsoft.com/en-us/sql/tools/sql-database-projects/concepts/sdk-style-projects) SDK is the better fix: `dotnet build` then builds it on any operating system.

### Keep secrets out of the logs

Avoid passing secrets as arguments: command lines can appear in logs. The NuGet CLI in .NET 11 reads the API key of `dotnet nuget push` from the `NUGET_API_KEY` environment variable, so a script can set it for the duration of the push instead of using `--api-key`. See [NuGet API key environment variables](https://learn.microsoft.com/en-us/nuget/reference/nuget-config-file#apikeys).

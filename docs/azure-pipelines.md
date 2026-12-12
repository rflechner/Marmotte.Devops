# Azure Pipelines

Run your `build.cs` in an Azure Pipelines YAML pipeline, pass it secrets, and read the pipeline context from C# with `AzureDevOps`. The pipeline only connects the agent to your build logic: the steps stay in the script, which you can run the same way on your machine.

## Run the build script

Install the .NET 11 SDK, then run the script. The repository is checked out by default:

```yaml
trigger:
  branches:
    include: [main]

pool:
  vmImage: ubuntu-latest

steps:
  - task: UseDotNet@2
    inputs:
      version: '11.0.x'

  - script: dotnet run --file build.cs -- --target Test
    displayName: Build and test
```

Pass arguments after `--`, as on your machine: `--target` selects a [target](targets.md), and the other arguments are yours to read with [`Args`](command-line-arguments.md). The script's exit code fails the step: `RunTarget` returns `1` when a target fails.

When a job is canceled, `RunTarget` handles the `SIGINT` or `SIGTERM` sent to the script: it cancels the token passed to the targets, so the commands started with it are stopped, and the remaining targets are skipped.

## Live output and legacy MSBuild tests

Target start and completion messages are flushed immediately. `Dotnet.Test` also prints and flushes plain
progress lines in redirected output, so the pipeline can show changing counters before the final summary.
Forwarded stdout and stderr are flushed after each chunk for `Shell.Execute(..., forwardOutput: true)`
and the commands that use it, including `VisualStudio.MSBuild` and `Dotnet.TestWithVSTest`.

On a Windows agent, an existing MSBuild target that launches a legacy test runner can use the same streaming:

```csharp
using Marmotte.Devops.DotnetCli;
using static Marmotte.Devops.Build.Targets;

Target("LegacyTests", cancellationToken => VisualStudio.MSBuild(o => o with
{
    Project = "Legacy.Tests.proj",
    Targets = ["Test"],
    Verbosity = Dotnet.Verbosity.Normal,
}, cancellationToken: cancellationToken));
```

Here, `Test` is a target defined by your project that invokes your test runner; replace it with your actual
target name. MSBuild does not supply a universal `Test` target. `VisualStudio.MSBuild` selects the latest
installed Visual Studio or Build Tools MSBuild. If the project requires a specific older `MSBuild.exe`, use
[`Shell.Execute`](running-commands.md) with that executable's full path and `forwardOutput: true`.

These legacy runs stream the text emitted by MSBuild and the runner. The structured `Dotnet.Test` counters
require Microsoft.Testing.Platform 2.5 or later in the 2.x series. For `vstest.console.exe`, enable its console
logger with `/Logger:console;verbosity=detailed` to see individual test results; pass this to the runner,
not directly to MSBuild. See Microsoft's [VSTest logger options](https://learn.microsoft.com/en-us/visualstudio/test/vstest-console-options#logging-example).

A flush forwards text already received by Marmotte. It cannot force a child runner to emit buffered messages,
or control when the Azure DevOps web interface refreshes its log view. See Azure Pipelines'
[logging guidance](https://learn.microsoft.com/en-us/azure/devops/pipelines/scripts/logging-commands#troubleshoot-logging-commands).

## Pass secrets

Secret variables are not exported to scripts: map each one under the step's `env`, then read it from the environment.

```yaml
  - script: dotnet run --file build.cs -- --publish
    displayName: Publish
    env:
      NUGET_API_KEY: $(NuGetApiKey)
      SYSTEM_ACCESSTOKEN: $(System.AccessToken)
```

```csharp
var apiKey = Environment.GetEnvironmentVariable("NUGET_API_KEY");
var token = AzureDevOps.System.AccessToken;
```

`AzureDevOps.System.AccessToken` is `null` unless `SYSTEM_ACCESSTOKEN` is mapped as above. Avoid passing secrets as command arguments, which can appear in logs: see [keep secrets out of the logs](running-commands.md#keep-secrets-out-of-the-logs).

## Read pipeline variables

Type `AzureDevOps.Build.` in your IDE to browse build variables. The groups follow Azure Pipelines naming, including `Agent`, `System.PullRequest`, and `Release`. They live in `Marmotte.Devops.ContinuousIntegration`.

```csharp
#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops.ContinuousIntegration;

if (AzureDevOps.IsRunning)
    Console.WriteLine($"Build {AzureDevOps.Build.BuildNumber} on {AzureDevOps.Build.SourceBranch}");

if (AzureDevOps.System.PullRequest.TargetBranch is { } target)
    Console.WriteLine($"Validating a pull request into {target}");
```

Each property reads a nullable string from the current process environment. A local run or a job outside a variable's scope gets `null` when the variable is absent. `IsRunning` checks `TF_BUILD`.

| Property | Variable | Example |
| --- | --- | --- |
| `Build.BuildId`, `Build.BuildNumber` | `Build.BuildId`, `Build.BuildNumber` | `1234`, `20261130.1` |
| `Build.DefinitionName` | `Build.DefinitionName` | The name of the pipeline. |
| `Build.Reason` | `Build.Reason` | `IndividualCI`, `PullRequest`, `Manual`, `Schedule` |
| `Build.SourceBranch`, `Build.SourceBranchName` | `Build.SourceBranch`, `Build.SourceBranchName` | `refs/heads/main`, `main` |
| `Build.SourceVersion` | `Build.SourceVersion` | The commit being built. |
| `Build.ArtifactStagingDirectory` | `Build.ArtifactStagingDirectory` | A local directory for the files to publish as artifacts. |
| `System.PullRequest.PullRequestId`, `System.PullRequest.TargetBranch` | `System.PullRequest.PullRequestId`, `System.PullRequest.TargetBranch` | The pull request being validated. |
| `Agent.OS`, `Agent.JobStatus` | `Agent.OS`, `Agent.JobStatus` | `Linux`, `Succeeded` |

For names that depend on your pipeline, use `AzureDevOps.GetVariable("resources.pipeline.upstream.runID")` with your resource alias. See the [predefined build variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/build/variables?view=azure-devops), [classic release variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/release/variables?view=azure-devops), and [pipeline resource variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/yaml-schema/resources-pipelines-pipeline?view=azure-pipelines).

## Report to the pipeline

Azure Pipelines reads [logging commands](https://learn.microsoft.com/en-us/azure/devops/pipelines/scripts/logging-commands) from the standard output of a step. Write them from the script:

```csharp
// Name the run after the version.
Console.WriteLine($"##vso[build.updatebuildnumber]{version}");

// A variable for the next steps of the job.
Console.WriteLine($"##vso[task.setvariable variable=PackageVersion]{version}");

// A warning shown on the run summary.
Console.WriteLine("##vso[task.logissue type=warning]Publishing was skipped.");
```

## Tags and Git history

Pipelines may check out a shallow history without tags. Fetch the whole history when the script reads tags with [`Git`](git.md), such as `LatestTag` and `Describe()`:

```yaml
steps:
  - checkout: self
    fetchDepth: 0
    fetchTags: true
```

A pipeline usually checks out a detached HEAD: `Git.Branch` is `null`, so read the branch from `AzureDevOps.Build.SourceBranchName` instead.

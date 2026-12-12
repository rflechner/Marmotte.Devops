# GitHub Actions

Run your `build.cs` in a GitHub Actions workflow, pass it secrets, and read the workflow context from C# with `GitHubActions`. The workflow only connects the runner to your build logic: the steps stay in the script, which you can run the same way on your machine.

## Run the build script

Check out the repository, install the .NET 11 SDK, then run the script:

```yaml
name: Build

on:
  push:
    branches: [main]
  pull_request:

jobs:
  build:
    runs-on: ubuntu-latest
    timeout-minutes: 30
    permissions:
      contents: read

    steps:
      - uses: actions/checkout@v7.0.1
        with:
          persist-credentials: false

      - uses: actions/setup-dotnet@v6.1.0
        with:
          dotnet-version: '11.0.x'

      - run: dotnet run --file build.cs -- --target Test
```

Pass arguments after `--`, as on your machine: `--target` selects a [target](targets.md), and the other arguments are yours to read with [`Args`](command-line-arguments.md). The script's exit code fails the step: `RunTarget` returns `1` when a target fails.

When a job is canceled, the runner sends `SIGTERM`: `RunTarget` cancels the token passed to the targets, so the commands started with it are stopped, and the remaining targets are skipped.

## Pass secrets

Secrets are not exported to the script: map them under the step's `env`, then read them from the environment.

```yaml
      - run: dotnet run --file build.cs -- --publish
        env:
          GITHUB_TOKEN: ${{ secrets.GITHUB_TOKEN }}
          NUGET_ORG_API_KEY: ${{ secrets.NUGET_ORG_API_KEY }}
```

```csharp
var nugetOrgApiKey = Environment.GetEnvironmentVariable("NUGET_ORG_API_KEY");
```

`GitHubActions.GithubToken` reads `GITHUB_TOKEN`. Unlike the other properties, it is read once, when the class is first used. Grant the job only the permissions the token needs, such as `packages: write` to push to GitHub Packages.

Avoid passing secrets as command arguments, which can appear in logs: see [keep secrets out of the logs](running-commands.md#keep-secrets-out-of-the-logs).

## Read workflow variables

Type `GitHubActions.` to browse workflow variables, or `GitHubActions.Runner.` for runner details. They live in `Marmotte.Devops.ContinuousIntegration`.

```csharp
#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops.ContinuousIntegration;

if (GitHubActions.IsRunning)
    Console.WriteLine($"{GitHubActions.Repository} run #{GitHubActions.RunNumber} on {GitHubActions.Runner.OS}");

if (GitHubActions.HeadRef is { Length: > 0 } source && GitHubActions.BaseRef is { Length: > 0 } target)
    Console.WriteLine($"Validating {source} into {target}");

if (GitHubActions.RefType == "tag")
    Console.WriteLine($"Releasing {GitHubActions.RefName}");
```

Each property reads the current environment value and returns `null` when the variable is absent, such as during a local run. `IsRunning` checks `GITHUB_ACTIONS`.

| Property | Variable | Example |
| --- | --- | --- |
| `Repository` | `GITHUB_REPOSITORY` | `rflechner/Marmotte.Devops` |
| `EventName` | `GITHUB_EVENT_NAME` | `push`, `pull_request`, `workflow_dispatch` |
| `Ref`, `RefName`, `RefType` | `GITHUB_REF`, `GITHUB_REF_NAME`, `GITHUB_REF_TYPE` | `refs/tags/v1.2.3`, `v1.2.3`, `tag` |
| `HeadRef`, `BaseRef` | `GITHUB_HEAD_REF`, `GITHUB_BASE_REF` | The source and target branches of a pull request. |
| `Sha` | `GITHUB_SHA` | The commit that triggered the workflow. |
| `RunId`, `RunNumber`, `RunAttempt` | `GITHUB_RUN_ID`, `GITHUB_RUN_NUMBER`, `GITHUB_RUN_ATTEMPT` | `42` |
| `Actor` | `GITHUB_ACTOR` | The account that triggered the workflow. |
| `Workspace` | `GITHUB_WORKSPACE` | The checkout directory. |
| `Runner.OS`, `Runner.Arch`, `Runner.Temp` | `RUNNER_OS`, `RUNNER_ARCH`, `RUNNER_TEMP` | `Linux`, `X64` |

Use `GitHubActions.GetVariable("BUILD_CONFIGURATION")` for a custom name exported through the workflow's `env`. The [GitHub Actions variables reference](https://docs.github.com/en/actions/reference/workflows-and-actions/variables#default-environment-variables) lists the defaults and when they are available.

## Report to the workflow

GitHub Actions reads files whose paths are in the environment. Append to them from the script:

```csharp
// A Markdown summary on the run page.
if (GitHubActions.StepSummary is { } summary)
    File.AppendAllText(summary, $"### Packages{Environment.NewLine}- MyLibrary {version}{Environment.NewLine}");

// A step output, read by later steps as steps.<id>.outputs.version.
if (GitHubActions.Output is { } outputs)
    File.AppendAllText(outputs, $"version={version}{Environment.NewLine}");
```

`GitHubActions.Env` is the file of environment variables for the next steps, in the same `name=value` format.

## Tags and Git history

By default, `actions/checkout` fetches a single commit without tags. Fetch the whole history when the script reads tags with [`Git`](git.md), such as `LatestTag` and `Describe()`:

```yaml
      - uses: actions/checkout@v7.0.1
        with:
          fetch-depth: 0
          persist-credentials: false
```

A workflow triggered by a tag checks out a detached HEAD at that tag: `Git.Branch` is `null`, and `GitHubActions.RefName` is the tag name.

## Example

This repository publishes its packages with the [Publish NuGet package workflow](../.github/workflows/publish-nuget.yml): on a tag, it runs `dotnet run --file build.cs -- --publish` with the automatic `GITHUB_TOKEN`. See [Contributing and releases](contributing.md#publish-to-github-packages).

# CI variables

`GitHubActions` and `AzureDevOps` expose the predefined variables of each CI provider as properties, so your IDE completes their names. Both live in `Marmotte.Devops.ContinuousIntegration`.

Each property reads the current environment value and returns `null` when the variable is absent, such as during a local run or in a job outside the variable's scope.

## GitHub Actions

Type `GitHubActions.` to browse workflow variables, or `GitHubActions.Runner.` for runner details.

```csharp
#!/usr/bin/env dotnet
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops.ContinuousIntegration;

if (GitHubActions.IsRunning)
    Console.WriteLine($"{GitHubActions.Repository} run #{GitHubActions.RunNumber} on {GitHubActions.Runner.OS}");

if (GitHubActions.HeadRef is { Length: > 0 } source && GitHubActions.BaseRef is { Length: > 0 } target)
    Console.WriteLine($"Validating {source} into {target}");
```

`IsRunning` checks `GITHUB_ACTIONS`. Use `GitHubActions.GetVariable("BUILD_CONFIGURATION")` for a custom name exported through the workflow's `env`. The [GitHub Actions variables reference](https://docs.github.com/en/actions/reference/workflows-and-actions/variables#default-environment-variables) lists the defaults and when they are available.

`GitHubActions.GithubToken` reads `GITHUB_TOKEN`, which GitHub does not export by default: map it in the step, such as `env: GITHUB_TOKEN: ${{ secrets.GITHUB_TOKEN }}`. Unlike the other properties, it is read once, when the class is first used.

## Azure Pipelines

Type `AzureDevOps.Build.` to browse build variables. The groups follow Azure Pipelines naming, including `Agent`, `System.PullRequest`, and `Release`.

```csharp
#!/usr/bin/env dotnet
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops.ContinuousIntegration;

if (AzureDevOps.IsRunning)
    Console.WriteLine($"Build {AzureDevOps.Build.BuildNumber} on {AzureDevOps.Build.SourceBranch}");

if (AzureDevOps.System.PullRequest.TargetBranch is { } target)
    Console.WriteLine($"Validating a pull request into {target}");
```

For names that depend on your pipeline, use `AzureDevOps.GetVariable("resources.pipeline.upstream.runID")` with your resource alias.

To read `AzureDevOps.System.AccessToken` in a YAML step, explicitly map `SYSTEM_ACCESSTOKEN: $(System.AccessToken)` under the step's `env`. See the [predefined build variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/build/variables?view=azure-devops), [classic release variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/release/variables?view=azure-devops), and [pipeline resource variables](https://learn.microsoft.com/en-us/azure/devops/pipelines/yaml-schema/resources-pipelines-pipeline?view=azure-pipelines).

# Marmotte.Devops

![Marmotte.Devops: the turquoise mascot at a laptop with separate Build and Deploy workflows above a wooden sign](docs/images/marmotte-devops-banner.png)

A minimalist C# toolkit for scripting builds and deployments with .NET file-based apps.

Write your automation as C# files, compose paths with `/`, find files with globs, and run commands with explicit results. Steps follow normal C# control flow: variables, functions, loops, and pattern matching. Run the same script on your machine and in CI.

📖 **[Documentation](docs/README.md)**, also published on the [project website](https://rflechner.github.io/Marmotte.Devops/).

Use Marmotte.Devops for [VS Code](extensions/vscode/README.md), [Visual Studio](extensions/visualstudio/README.md), or [JetBrains Rider](extensions/rider/README.md) to run targets, inspect execution plans, follow dependencies, and validate the target graph while editing a script.

## Build and Deploy

Marmotte.Devops is the repository and solution name. Build and Deploy have separate responsibilities: **Build** compiles, tests, and packages applications; **Deploy** handles remote execution and delivery to target machines.

| Component | Responsibility | Entry point |
| --- | --- | --- |
| [Marmotte.Devops](src/Marmotte.Devops) | Shared APIs: paths, processes, .NET CLI commands, command-line arguments, Git, and environment variables. | Brought by Build, Deploy, and Ai. |
| [Marmotte.Devops.Build](src/Marmotte.Devops.Build) | Build orchestration with named targets, and version computation. | [Getting started](docs/getting-started.md) and the repository's own [build.cs](build.cs). |
| [Marmotte.Devops.Deploy](src/Marmotte.Devops.Deploy) | Shared `IRemoteSession` contract, deployment steps, offline plans and rollback. | [One deployment over SSH or WinRM](docs/winrm-service.md). |
| [Marmotte.Devops.PowerShell.Generator](src/Marmotte.Devops.PowerShell.Generator) | Generate C# wrappers for the PowerShell commands your deployment uses. | [PowerShell and IIS command completion](docs/powershell.md). |
| [Marmotte.Deploy.Unix](src/Marmotte.Deploy.Unix) | OpenSSH sessions, remote commands and file transfers for Unix and Windows hosts. | [deploy-ssh.cs](deploy-ssh.cs) and the [SSH deployment guide](docs/ssh-deploy.md). |
| [Marmotte.Devops.Ai](src/Marmotte.Devops.Ai) | Optional LLM calls through the official OpenAI SDK, including compatible local servers. | [LLM guide](docs/llm.md) and [Unsloth sample](samples/Llm/README.md). |
| [Marmotte.Devops.Mcp](src/Marmotte.Devops.Mcp) | MCP stdio server packaged as a .NET tool: search guides, inspect APIs and inherited options, and read method implementations. | [Installation and MCP client configuration](src/Marmotte.Devops.Mcp/README.md). |
| [Marmotte.Deploy.Windows](src/Marmotte.Deploy.Windows) | Experimental WinRM sessions and Windows service deployment over either transport. Built from source only. | [deploy-winrm.cs](deploy-winrm.cs), [deploy-service.cs](deploy-service.cs) and the [Windows remoting guide](docs/windows-remoting-poc.md). |

## Project status

> **Experimental proof of concept — not production-ready.**
> The API is still evolving and may change without compatibility guarantees.

<img src="docs/images/references/experimental-proof-of-concept.png" alt="The Marmotte mascot experimenting beside an Experimental Proof of Concept sign" width="320" />

| API | Purpose | Guide |
| --- | --- | --- |
| `Targets` | Declare named targets with dependencies and conditions, then run one from the command line. | [Targets](docs/targets.md) |
| `Banner` | Display the marmot mascot and the Marmotte.Devops title in the console. | [Console banner](docs/getting-started.md#display-the-console-banner) |
| `Shell` | Run an executable asynchronously, with separate arguments, an optional working directory and explicit results. | [Running commands](docs/running-commands.md) |
| `Dotnet` | Call the .NET CLI through typed wrappers such as `Build`, `Test`, and `Pack`. | [Running commands](docs/running-commands.md#use-the-net-cli) |
| `Dotnet.PublishContainer` | Publish .NET applications as container images without a Dockerfile, locally, to a registry, or to an archive. | [Docker images and Harbor](docs/docker.md) |
| `VisualStudio` | Run the `MSBuild.exe` of Visual Studio for projects that `dotnet build` cannot build, such as legacy `.sqlproj`. | [Running commands](docs/running-commands.md#build-with-the-msbuild-of-visual-studio) |
| `AspNetCore` | Start ASP.NET Core apps with dynamic Kestrel ports, discover addresses, and manage their lifetime. | [ASP.NET Core](docs/aspnetcore.md) |
| `PathInfo` | Compose paths, enumerate glob matches, and display Spectre.Console directory trees. | [Paths and globs](docs/paths-and-globs.md) |
| `Args` | Read typed options from the script's command line. | [Command-line arguments](docs/command-line-arguments.md) |
| `Env` | Read required environment variables with explicit errors when missing or blank. | [Environment variables](docs/command-line-arguments.md#environment-variables) |
| `Git` | Read the branch, commits and tags of a repository, then stage, commit and tag, with LibGit2Sharp. | [Git](docs/git.md) |
| `GitHubActions`, `AzureDevOps` | Read CI variables with IDE completion, and report to the CI. | [GitHub Actions](docs/github-actions.md), [Azure Pipelines](docs/azure-pipelines.md) |
| `Ssh` | Test an SSH connection and upload files with OpenSSH. | [SSH deployment](docs/ssh-deploy.md) |
| `Llm`, `LlmTools`, `LlmToolNames` | Ask a model for text, invoke MCP tool classes, or compose built-in Dotnet, Shell, Git, CI and file tools. | [LLM calls](docs/llm.md) |

Targets run one after another; there is no parallel execution or incremental build engine.

## Quick look

```csharp
#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops.DotnetCli;
using static Marmotte.Devops.Build.Targets;

Target("Restore", () => Dotnet.Restore());
Target("Build", ["Restore"], () => Dotnet.Build());
Target("Test", ["Build"], () => Dotnet.Test());

return await RunTarget(args, defaultTarget: "Test");
```

```sh
dotnet run --file build.cs                              # Restore, Build, Test
dotnet run --file build.cs -- --target Test --no-deps   # Test alone, to debug it
dotnet run --file build.cs -- --plan                    # print the plan without running targets
```

Requires the .NET 11 SDK. [Getting started](docs/getting-started.md) walks through a complete script.

## Samples

See [samples/](samples/README.md) for small runnable projects, including integration tests against two ASP.NET Core APIs.

## Contributing

To build and test the solution, release packages, or update the website, see [Contributing and releases](docs/contributing.md).

## Mascot and license

Marmotte.Devops shares the turquoise mascot and red scarf used by [Marmotte.ChatUi](https://github.com/rflechner/Marmotte.ChatUi). Its banner shows the mascot at a laptop with separate Build and Deploy workflows above the Marmotte.Devops sign. A matching [logo](docs/images/marmotte-devops-logo.png) is available for reuse. All images are stored locally; see [image provenance](docs/images/README.md).

Licensed under the [BSD 3-Clause License](LICENSE).

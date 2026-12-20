# Marmotte.Devops documentation

Marmotte.Devops is a minimalist C# toolkit for scripting builds and deployments with .NET file-based apps. These guides are written in this folder and also published on the [project website](https://rflechner.github.io/Marmotte.Devops/docs/).

> 🧪 **Experimental proof of concept, not production-ready.** The API is still evolving and may change without compatibility guarantees.

## Start here

| Guide | What you will find |
| --- | --- |
| [Getting started](getting-started.md) | Prerequisites, the NuGet package, and a complete `build.cs` for your own repository. |
| [MCP for coding agents](mcp.md) | Give your agent documentation, API references, examples, and method source code; install and configure the MCP server. |

## Build

`Marmotte.Devops.Build` compiles, tests and packages applications. It brings the shared `Marmotte.Devops` package, which holds paths, processes, Git and CI helpers.

| Guide | What you will find |
| --- | --- |
| [Targets](targets.md) | Named targets, dependencies, conditions, `--target`, `--plan`, `--no-deps` and cancellation. |
| [Running commands](running-commands.md) | `Shell` results, interactive processes, the typed `Dotnet` wrappers, and the `MSBuild.exe` of Visual Studio. |
| [Docker](docker.md) | Build and run .NET container images without a Dockerfile, then publish to a fictional local Harbor registry. |
| [ASP.NET Core](aspnetcore.md) | Start APIs on dynamic ports, discover bound addresses, check health, and stop them after integration tests. |
| [Paths and globs](paths-and-globs.md) | `PathInfo`, the `/` operator, glob enumeration, and Spectre.Console directory trees. |
| [Command-line arguments](command-line-arguments.md) | Typed options for your scripts with `Args`. |
| [Git](git.md) | Read the branch, commits and tags, then stage, commit and tag. |
| [LLM calls](llm.md) | Use `Marmotte.Devops.Ai` with OpenAI or a compatible local endpoint to explain failures in a build script. |

## CI integrations

CI runs the same script as your machine. The YAML only installs the SDK and runs it; the script reads the CI context with IDE completion.

| Guide | What you will find |
| --- | --- |
| [GitHub Actions](github-actions.md) | A workflow that runs `build.cs`, secrets, `GitHubActions` variables, job summaries and step outputs. |
| [Azure Pipelines](azure-pipelines.md) | A pipeline that runs `build.cs`, secret variables, `AzureDevOps` variables and logging commands. |

## Deploy

`Marmotte.Devops.Deploy` defines `IRemoteSession` and the deployment workflow. Choose OpenSSH from `Marmotte.Deploy.Unix` or WinRM from `Marmotte.Deploy.Windows` when you connect. Both can target Windows.

| Guide | What you will find |
| --- | --- |
| [SSH deployment](ssh-deploy.md) | OpenSSH setup on Windows, Linux and macOS targets, and the `deploy-ssh.cs` smoke test. |
| [PowerShell command wrappers](powershell.md) | Generate C# methods for selected commands, including IIS administration, with the `marmotte-ps` .NET tool. |
| [Windows service deployment](winrm-service.md) | Preview and run the same steps over SSH or WinRM, with rollback on failure. |
| [Windows remoting](windows-remoting-poc.md) | ⚠️ **Not ready, not fully tested.** The PowerShell Remoting / WinRM proof of concept and `deploy-winrm.cs`, only tried on a local loopback session. |

## Samples

Explore complete, runnable use cases that combine the toolkit's building blocks.

| Sample | What you will build |
| --- | --- |
| [All samples](samples.md) | The catalog of standalone projects and build scripts. |
| [Two APIs and integration tests](sample-aspnetcore-integration-tests.md) | Start two real HTTPS APIs, assign collision-free ports, run xUnit tests, and clean up automatically. |
| [LLM release notes](sample-llm-release-notes.md) | Let a model inspect Git changes and write a Markdown draft through selected built-in tools. |

## Project

| Guide | What you will find |
| --- | --- |
| [Contributing and releases](contributing.md) | Build and test the solution, versioning, NuGet publishing, and the documentation website. |

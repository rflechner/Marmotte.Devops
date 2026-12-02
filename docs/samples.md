# Samples

Learn Marmotte.Devops through small, runnable projects that solve real build
and deployment problems. Each sample combines the toolkit's APIs in an
ordinary C# build script you can read, run and adapt.

## Build and integration testing

| Sample | What it demonstrates |
| --- | --- |
| [Two APIs and integration tests](sample-aspnetcore-integration-tests.md) | Start two HTTPS ASP.NET Core applications, discover dynamic ports without parsing logs, wait for health checks, run xUnit integration tests, and clean up the processes. |
| [LLM calls with Unsloth](../samples/Llm/README.md) | Connect to a local model and explain a sample test failure through `Llm.Connect(...).Model(...).Ask(...)`. |
| [Explain a real failing test](../samples/LlmTestFailure/README.md) | Run xUnit, display an automatic LLM diagnosis in a Spectre.Console panel, and keep the pipeline failed. |

## Run the samples

All samples live under [samples/](../samples/README.md) in the repository.
Each has its own directory, README and build script. They reference the
local Marmotte.Devops projects, so you can experiment with the code in
your checkout before a new package version is published.

Clone the repository and use the .NET 11 SDK:

```sh
git clone https://github.com/rflechner/Marmotte.Devops.git
cd Marmotte.Devops
dotnet run --file samples/AspNetCoreStart/build.cs -- --plan
```

Open the individual guide for its prerequisites and execution command.

For the building blocks themselves, see [Getting started](getting-started.md)
and [Targets](targets.md).

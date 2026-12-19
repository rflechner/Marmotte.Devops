# Contributing and releases

This page covers the Marmotte.Devops repository itself: building and testing the solution, its own `build.cs`, versioning, NuGet publishing, and the documentation website.

## Build and test the solution

The solution is [Marmotte.Devops.slnx](../Marmotte.Devops.slnx). [Directory.Build.props](../Directory.Build.props) defines the target framework, the language version and the default package version. [global.json](../global.json) requires a .NET 11 SDK (`11.0.0` or a later stable feature band) and selects Microsoft.Testing.Platform for tests. Package versions are managed centrally in [Directory.Packages.props](../Directory.Packages.props).

From the repository root:

```sh
dotnet restore Marmotte.Devops.slnx
dotnet build Marmotte.Devops.slnx --configuration Release --no-restore
dotnet test --solution Marmotte.Devops.slnx --configuration Release --no-build --no-restore
```

The tests cover path composition and normalization, glob matching, process results, argument handling, working directories, .NET command execution, targets, Git operations on temporary repositories, and SSH upload plans. Some process tests intentionally invoke failing commands, so their console output includes expected errors. Tests that rely on the Unix `test` executable are skipped on Windows, and tests of Windows path forms are skipped elsewhere. The SSH upload tests run only when `MARMOTTE_SSH_HOST` points to a real SSH server.

The ASP.NET Core sample test is explicit and is skipped by the solution test
command because its APIs are not started by that command. Run it through its
own script, which starts both APIs and enables the test with `--explicit on`:

```sh
dotnet run --file samples/AspNetCoreStart/build.cs
```

It requires a trusted development certificate; see the
[sample guide](sample-aspnetcore-integration-tests.md) for local and CI setup.

The [LLM failure sample](../samples/LlmTestFailure/README.md) also contains an
explicit test, which deliberately fails to demonstrate automatic diagnosis.
The solution test command skips that test. Its own script enables it, displays
the LLM explanation, and is expected to exit with code 1:

```sh
dotnet run --file samples/LlmTestFailure/build.cs
```

## The repository's build.cs

[build.cs](../build.cs) builds Marmotte.Devops with Marmotte.Devops. It references the local projects through `#:project`, so it does not depend on an already published package.

| Target | Depends on | Action |
| --- | --- | --- |
| `Clean` | | Recreates `artefacts/nugets`, so stale packages are never published, then cleans the solution. |
| `Restore` | | Restores the solution. |
| `GenerateDocumentation` | `Restore` | Extracts the API documentation, guides, examples, and method bodies into `artefacts/mcp/knowledge.json`, using the build's version. |
| `Build` | `Clean`, `GenerateDocumentation` | Builds the solution in Release and embeds the generated knowledge index in the MCP server. |
| `Test` | `Build` | Runs the tests. |
| `Pack` | `Test` | Packs `Marmotte.Devops`, `Marmotte.Devops.Build`, `Marmotte.Devops.Deploy`, `Marmotte.Deploy.Unix`, `Marmotte.Devops.Ai`, and the `Marmotte.Devops.Mcp` .NET tool into `artefacts/nugets`, and fails when no package was produced. |
| `Publish` (default) | `Pack` | Pushes the packages to GitHub Packages. Runs only with `--publish`; skipped otherwise. |
| `PromoteNugets` | | Copies already published packages from GitHub Packages to nuget.org, without rebuilding them. |

```sh
dotnet run --file build.cs                                      # Clean, Restore, GenerateDocumentation, Build, Test, Pack (Publish is skipped)
dotnet run --file build.cs -- --target Build                     # Clean, Restore, GenerateDocumentation, Build
dotnet run --file build.cs -- --target GenerateDocumentation     # Restore and regenerate the knowledge index
dotnet run --file build.cs -- --target Pack --no-deps             # Pack only, after a build
dotnet run --file build.cs -- --plan                             # print the plan without running targets
```

`Marmotte.Deploy.Windows` is built and tested with the solution, but it is not packed.

`Build` passes the generated file as the `McpKnowledgePath` MSBuild property, so
the MCP project embeds it without running the extractor again. A documentation
generation failure stops the target chain before `Build`. Direct builds of the
MCP project still generate their own index when `McpKnowledgePath` is not set.

## Versioning

`build.cs` computes the package version with `AppVersion` before running any target, then passes it to every command as the `Version` MSBuild property:

1. `--version <version>`, when given, is used as is.
2. Otherwise, the latest tag reachable from HEAD is used, without its leading `v`. When that tag has no prerelease label, a label is added for the current branch:

   | Branch | Label | Example from tag `v0.2.0` |
   | --- | --- | --- |
   | `main`, `master`, detached HEAD (tag builds), other branches | none | `0.2.0` |
   | `develop` | `beta` | `0.2.0-beta` |
   | `release/*` | `rc` | `0.2.0-rc` |
   | `feature/*`, `feat/*` | `alpha` | `0.2.0-alpha` |
   | `bugfix/*` | `patch` | `0.2.0-patch` |

3. Without a tag, the version of [Directory.Build.props](../Directory.Build.props) applies.

The version must be a valid NuGet version, otherwise packing fails.

## Publish to GitHub Packages

To publish from your machine to `https://nuget.pkg.github.com/rflechner/index.json`, set `GITHUB_TOKEN` to a personal access token (classic) with `write:packages`, then run:

```sh
dotnet run --file build.cs -- --publish
dotnet run --file build.cs -- --publish --version 0.1.1
```

Existing package versions are skipped with `--skip-duplicate`, so increment the version to release changes. The script passes the token through `NUGET_API_KEY`, supported by the NuGet CLI in .NET 11, without adding it to command arguments, logs or configuration files.

### Publish a GitHub release from a tag

The [release workflow](../.github/workflows/publish-nuget.yml) runs on creation of a Git tag. Use a NuGet version with an optional leading `v`. Both `v0.1.1` and `0.1.1` produce package version `0.1.1`. A tag such as `v0.2.0-preview.1` produces a GitHub pre-release and leaves the latest stable release unchanged. Moving or deleting a tag does not publish anything.

1. The [VS Code](../.github/workflows/test-vscode-extension.yml), [Rider](../.github/workflows/test-rider-extension.yml) and [Visual Studio](../.github/workflows/test-visualstudio-extension.yml) workflows run in parallel. They test and package the VS Code VSIX with Node.js 24, the Rider ZIP with JDK 21, and the Visual Studio VSIX on Windows with the .NET 10 SDK. Each extension keeps its own version; update its package metadata when shipping changes.
2. After all three extensions pass, the .NET job runs the HTTPS integration sample, builds and tests the solution, and publishes the packages to GitHub Packages.
3. The release job attaches both tested VSIX files, the installable Rider ZIP and the same five `.nupkg` files from the build. Only this job has `contents: write`. The workflow uses the built-in GitHub token. Promotion to nuget.org remains a separate operation.

### Prepare release notes

For custom notes, commit an English Markdown file at `.github/release-notes/<version>.md` before tagging. For example, `v0.2.0-preview.1` reads `.github/release-notes/0.2.0-preview.1.md`. The workflow supplies the title. If the file is absent or empty, GitHub generates notes automatically.

Use the repository skill in Codex to draft the file from the changes since the previous tag. For example, ask `$marmotte-release-notes Prepare notes for v0.2.0-preview.1 from HEAD.` Review the notes and include them in the commit you intend to tag.

Once the release commit is ready, create and push its tag.

```sh
git tag v0.1.1
git push origin v0.1.1
```

If only the release job fails, inspect the run artifacts and any draft on GitHub before rerunning the failed job. Avoid replacing a published release or moving its tag.

## Promote to nuget.org

The [Promote NuGet packages workflow](../.github/workflows/promote-nuget.yml) is started by hand, with the version to promote. It runs the `PromoteNugets` target: the five packages are downloaded from GitHub Packages at that exact version and pushed to nuget.org, so the binaries promoted are the ones that were tested and published.

```sh
dotnet run --file build.cs -- --target PromoteNugets --version 0.1.1
```

The target requires `GITHUB_TOKEN` and `GITHUB_ACTOR` to read GitHub Packages, and `NUGET_ORG_API_KEY` to push to nuget.org. The workflow gets a short-lived nuget.org key through [trusted publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) with `NuGet/login`, for the nuget.org account named by the `NUGET_USER` secret.

## Regenerate the Dotnet API

The typed `Dotnet` wrappers are generated from the help of the installed .NET SDK. See the [generator guide](../tools/generate-dotnet/README.md).

## Documentation and website

The guides are Markdown files in [docs](README.md), readable on GitHub. The [website](../website/README.md) renders them as HTML pages with the same look as the landing page.

[build-website.cs](../build-website.cs) builds the website with Marmotte.Devops itself, as targets:

```sh
dotnet run --file build-website.cs                    # Clean, Generate: writes artefacts/website
dotnet run --file build-website.cs -- --target Serve  # then serves it with Kestrel on http://localhost:8080/
```

`Generate` fails when a guide links to a missing file or a heading that does not exist. The [Publish website workflow](../.github/workflows/publish-website.yml) builds and deploys the website to GitHub Pages when `main` changes. See the [website build guide](../tools/website/README.md).

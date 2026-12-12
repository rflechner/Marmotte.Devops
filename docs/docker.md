# Docker images and Harbor

Build a .NET application as a Docker image, run it locally, then publish it directly to a fictional local Harbor registry. `Dotnet.PublishContainer` uses the .NET SDK's `PublishContainer` target, so this workflow needs no Dockerfile.

## Prerequisites

- The **.NET 11 SDK** and a version of `Marmotte.Devops.Build` that includes `Dotnet.PublishContainer`. See [Getting started](getting-started.md#reference-the-package) for package sources.
- Docker running in Linux container mode for the local build and run steps.
- Access to NuGet and the base image registry, normally `mcr.microsoft.com`.
- For the push step, an existing Harbor installation reachable from the machine running the script.

The SDK builds the image itself. A local Docker daemon is needed when loading or running it locally; a direct registry push does not require a daemon. See Microsoft's [SDK container publishing guide](https://learn.microsoft.com/en-us/dotnet/core/containers/sdk-publish).

## Create a small application

From an empty working folder, create an ASP.NET Core application:

```sh
dotnet new web --name Hello.Api --output src/Hello.Api
```

The generated application answers `Hello World!` at `/`. The following script uses its project at `src/Hello.Api/Hello.Api.csproj`; replace that path to containerize your own application.

## Write the Docker targets

Save this as `docker.cs` beside the `src` directory:

```csharp
#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:property PublishAot=false
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops;
using Marmotte.Devops.DotnetCli;
using static Marmotte.Devops.Build.Targets;

PathInfo root = Runtime.GetScriptDirectory();
var arguments = Args.ParseCommandLineArgs(args);
var tag = arguments.GetStringOrDefault("--image-tag", "1.0.0");
var runtime = arguments.GetStringOrDefault("--runtime", "linux-x64");
var registry = arguments.GetStringOrDefault("--registry", "harbor.local.test:8443");

Dotnet.PublishOptions ImageOptions(Dotnet.PublishOptions options) => options with
{
    Project = root / "src" / "Hello.Api" / "Hello.Api.csproj",
    Configuration = "Release",
    Runtime = runtime,
    ContainerRepository = "demo/hello-api",
    ContainerImageTag = tag,
};

Target("DockerBuild", cancellationToken => Dotnet.PublishContainer(
    o => ImageOptions(o) with { LocalRegistry = "Docker" },
    workingDirectory: root, cancellationToken: cancellationToken));

Target("DockerPush", cancellationToken => Dotnet.PublishContainer(
    o => ImageOptions(o) with { ContainerRegistry = registry },
    workingDirectory: root, cancellationToken: cancellationToken));

return await RunTarget(args, defaultTarget: "DockerBuild");
```

Both targets restore, compile, and package the application through `dotnet publish`. `DockerBuild` loads the result into Docker; `DockerPush` builds and pushes directly to Harbor. They are independent: `DockerPush` does not upload the image from a previous `DockerBuild` run and does not depend on it.

Returning the `ShellExecuteResult` from each target makes a failed build or push fail the script. Each command also receives the target's cancellation token. See [Targets](targets.md) for composing these steps into a larger pipeline.

## Build and run locally

The default target only builds the local image:

```sh
dotnet run --file docker.cs
docker image inspect demo/hello-api:1.0.0
docker run --rm --platform linux/amd64 --publish 127.0.0.1:5080:8080 --env ASPNETCORE_HTTP_PORTS=8080 demo/hello-api:1.0.0
```

In another terminal, call the application:

```sh
curl http://localhost:5080/
```

The response is `Hello World!`. Stop the container with **Ctrl+C**; `--rm` removes the stopped container while keeping the image. The port mapping exposes the application on the host's loopback address. See [Docker's run reference](https://docs.docker.com/reference/cli/docker/container/run/) for these options.

The script defaults to `linux-x64`. For an ARM64 machine, build with `--runtime linux-arm64` and use `--platform linux/arm64` in the run command:

```sh
dotnet run --file docker.cs -- --runtime linux-arm64
```

## Prepare the fictional local Harbor

This guide assumes Harbor is already installed; the script does not install it. Use the following example values, replacing them with your own registry details:

| Setting | Example | Meaning |
| --- | --- | --- |
| Harbor address | `https://harbor.local.test:8443` | The local Harbor web interface and HTTPS registry. |
| `ContainerRegistry` | `harbor.local.test:8443` | Host and port only, without `https://` or a project path. |
| Harbor project | `demo` | A regular Harbor project created before pushing. |
| `ContainerRepository` | `demo/hello-api` | Harbor project plus image repository name. |
| `ContainerImageTag` | `1.0.0` | The image version. |
| Full image reference | `harbor.local.test:8443/demo/hello-api:1.0.0` | The name used to pull or run the published image. |

Make `harbor.local.test` resolve to the machine hosting Harbor. If Harbor's HTTPS port is exposed on your own machine at port 8443, an example hosts-file entry is:

```text
127.0.0.1 harbor.local.test
```

Use the Harbor machine's address instead of `127.0.0.1` when it runs on another host or VM. Configure Harbor for that hostname and port, with a matching HTTPS certificate trusted by the machine running .NET and by Docker. See Harbor's [installation guide](https://goharbor.io/docs/main/install-config/) and [HTTPS configuration](https://goharbor.io/docs/main/install-config/configure-https/).

Open the Harbor interface, create a regular project named `demo`, and give your account permission to push to it. Harbor requires the project to exist before the first push; it creates the `hello-api` repository when the image arrives. See [pushing images to Harbor](https://goharbor.io/docs/main/working-with-projects/working-with-images/pulling-pushing-images/).

Authenticate from the same user account that runs `docker.cs`:

```sh
docker login harbor.local.test:8443
```

Enter your Harbor username and password at the prompts. The .NET SDK reuses Docker's saved registry credentials; no password belongs in `docker.cs`. See [.NET registry authentication](https://learn.microsoft.com/en-us/dotnet/core/containers/overview#authenticate-to-container-registries).

## Publish to Harbor

Select the push target explicitly:

```sh
dotnet run --file docker.cs -- --target DockerPush --image-tag 1.0.0
```

This builds the application in Release mode and publishes `harbor.local.test:8443/demo/hello-api:1.0.0` directly from the SDK. There is no separate `docker push` step.

To use another registry or architecture, override the script's arguments:

```sh
dotnet run --file docker.cs -- --target DockerPush --registry harbor.local.test:8443 --runtime linux-arm64 --image-tag 1.0.1
```

You can inspect the selected target without building or contacting Harbor:

```sh
dotnet run --file docker.cs -- --target DockerPush --plan
```

### Verify the published image

In Harbor, open **Projects > demo > Repositories > hello-api** and look for the `1.0.0` tag. Pull that tag and run it with Docker:

```sh
docker pull harbor.local.test:8443/demo/hello-api:1.0.0
docker run --rm --platform linux/amd64 --publish 127.0.0.1:5080:8080 --env ASPNETCORE_HTTP_PORTS=8080 harbor.local.test:8443/demo/hello-api:1.0.0
```

After stopping the earlier local container, the same `curl http://localhost:5080/` request returns `Hello World!` from the image pulled from Harbor.

## If your local Harbor uses HTTP

For a local development instance exposed at `http://harbor.local.test:8081`, Docker and the .NET SDK both need to allow that HTTP registry. Use HTTPS for shared environments.

Add this registry to the existing Docker daemon configuration, preserving other settings, then restart Docker. Docker Desktop exposes this configuration under [Settings > Docker Engine](https://docs.docker.com/desktop/settings-and-maintenance/settings/#docker-engine); Docker Engine on Linux uses `/etc/docker/daemon.json`.

```json
{
  "insecure-registries": ["harbor.local.test:8081"]
}
```

Log into that exact host and port, then allow HTTP for this SDK invocation. The following syntax is for Bash or Zsh:

```sh
docker login harbor.local.test:8081
DOTNET_CONTAINER_INSECURE_REGISTRIES=harbor.local.test:8081 \
  dotnet run --file docker.cs -- --target DockerPush --registry harbor.local.test:8081
```

Use `harbor.local.test:8081/demo/hello-api:1.0.0` when pulling the result. The hostname and port must match in the login, Docker configuration, environment variable, and `--registry` argument. The SDK recognizes `DOTNET_CONTAINER_INSECURE_REGISTRIES` starting with .NET 9; see [.NET insecure registry configuration](https://learn.microsoft.com/en-us/dotnet/core/containers/overview#using-insecure-registries).

## More container options

The helper reuses all `Dotnet.PublishOptions`, including `Framework`, `Runtime`, and `Configuration`. It enables SDK container support for console applications too.

| Option | Use |
| --- | --- |
| `ContainerImageTags = ["1.0.0", "latest"]` | Publish multiple tags; use this instead of `ContainerImageTag`. |
| `ContainerBaseImage` | Choose a specific base image, including its tag. |
| `ContainerFamily = "alpine"` | Select a base image family when the SDK chooses the image. |
| `ContainerArchiveOutputPath` | Export an archive instead of loading or pushing the image. |

See [container publishing options](running-commands.md#publish-a-container-without-a-dockerfile) for additional examples and Microsoft's [container configuration reference](https://learn.microsoft.com/en-us/dotnet/core/containers/publish-configuration) for the underlying MSBuild properties.

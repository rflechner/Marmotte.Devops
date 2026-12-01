namespace Marmotte.Devops.DotnetCli;

public static partial class Dotnet
{
    /// <summary>Publishes a .NET application as a container image without a Dockerfile.</summary>
    /// <remarks>
    /// Runs <c>dotnet publish /t:PublishContainer</c> and enables SDK container support, including for console apps.
    /// Uses the SDK's defaults for the configuration, target platform, base image, repository, and tags.
    /// By default, the image is loaded into the local Docker or Podman daemon.
    /// Set <see cref="PublishOptions.ContainerRegistry"/> to push to an authenticated registry, or
    /// <see cref="PublishOptions.ContainerArchiveOutputPath"/> to write an archive without a daemon.
    /// Requires container support in the installed SDK (built in since SDK 8.0.200).
    /// </remarks>
    /// <param name="configure">Customizes the publish and container options, starting from <see cref="PublishOptions.Default"/>.</param>
    /// <param name="workingDirectory">The directory to run in, or null for the current directory.</param>
    /// <param name="cancellationToken">Kills the dotnet process and its child processes when canceled.</param>
    public static Task<Shell.ShellExecuteResult> PublishContainer(
        Func<PublishOptions, PublishOptions>? configure = null,
        PathInfo? workingDirectory = null,
        CancellationToken cancellationToken = default)
        => Publish(options =>
        {
            options = configure is null ? options : configure(options);
            return options with
            {
                AdditionalArguments = [.. options.AdditionalArguments, "/t:PublishContainer", "-p:EnableSdkContainerSupport=true"],
            };
        }, workingDirectory, cancellationToken);

    public sealed partial record PublishOptions
    {
        /// <summary>The image name, optionally including a namespace, such as <c>my-team/my-api</c>.</summary>
        [MSBuildProperty("ContainerRepository")]
        public string? ContainerRepository { get; init; }

        /// <summary>The destination registry, such as <c>ghcr.io</c>. When unset, the SDK uses the local daemon.</summary>
        [MSBuildProperty("ContainerRegistry")]
        public string? ContainerRegistry { get; init; }

        /// <summary>A single image tag. Use <see cref="ContainerImageTags"/> for multiple tags.</summary>
        [MSBuildProperty("ContainerImageTag")]
        public string? ContainerImageTag { get; init; }

        /// <summary>Image tags, such as <c>["1.2.3", "latest"]</c>. Leave empty to use the project's tags or SDK default.</summary>
        [MSBuildProperty("ContainerImageTags")]
        public IReadOnlyList<string> ContainerImageTags { get; init; } = [];

        /// <summary>The fully qualified base image, including its tag. When unset, the SDK chooses a suitable .NET image.</summary>
        [MSBuildProperty("ContainerBaseImage")]
        public string? ContainerBaseImage { get; init; }

        /// <summary>A base image family, such as <c>alpine</c>. Ignored by the SDK when <see cref="ContainerBaseImage"/> is set.</summary>
        [MSBuildProperty("ContainerFamily")]
        public string? ContainerFamily { get; init; }

        /// <summary>Writes the image to this archive path instead of publishing to a registry or local daemon.</summary>
        [MSBuildProperty("ContainerArchiveOutputPath")]
        public PathInfo? ContainerArchiveOutputPath { get; init; }

        /// <summary>The local container tool, such as <c>Docker</c> or <c>Podman</c>. When unset, the SDK chooses.</summary>
        [MSBuildProperty("LocalRegistry")]
        public string? LocalRegistry { get; init; }
    }
}

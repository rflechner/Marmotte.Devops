using Marmotte.Devops.DotnetCli;
using Xunit;
using static Marmotte.Devops.Shell;

namespace Marmotte.Devops.Build.Tests;

public sealed class PublishContainerTests : IDisposable
{
    private readonly PathInfo _directory = Directory.CreateTempSubdirectory("marmotte-container-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Container_options_preserve_publish_defaults()
    {
        _ = Dotnet.PublishOptions.Default with { ContainerImageTags = ["1.2.3", "latest"] };

        Assert.Empty(Dotnet.PublishOptions.Default.ToArguments());
    }

    [Fact]
    public void Container_properties_are_typed_and_lists_are_quoted_for_msbuild()
    {
        var options = Dotnet.PublishOptions.Default with
        {
            Project = "My App.csproj",
            Runtime = "linux-arm64",
            ContainerRepository = "team/my-api",
            ContainerRegistry = "localhost:5000",
            ContainerImageTags = ["1.2.3", "latest"],
            ContainerBaseImage = "mcr.microsoft.com/dotnet/aspnet:11.0",
            ContainerFamily = "alpine",
            ContainerArchiveOutputPath = "output/my image.tar.gz",
            LocalRegistry = "Podman",
            AdditionalArguments = ["-bl"],
        };

        Assert.Equal(
            [
                "My App.csproj", "--runtime", "linux-arm64",
                $"-p:ContainerArchiveOutputPath={Path.Combine("output", "my image.tar.gz")}",
                "-p:ContainerBaseImage=mcr.microsoft.com/dotnet/aspnet:11.0",
                "-p:ContainerFamily=alpine",
                "-p:ContainerImageTags=\"1.2.3;latest\"",
                "-p:ContainerRegistry=localhost:5000",
                "-p:ContainerRepository=team/my-api",
                "-p:LocalRegistry=Podman", "-bl",
            ], options.ToArguments());
    }

    [Fact]
    public void Typed_properties_override_raw_properties_ignoring_case()
    {
        var options = Dotnet.PublishOptions.Default
            .WithProperty("containerrepository", "old")
            .WithProperty("ContainerImageTag", "from-project")
            .WithProperty("Version", "1.2.3") with { ContainerRepository = "my-api" };

        var arguments = options.ToArguments();
        Assert.Equal(3, arguments.Count);
        Assert.Contains("-p:ContainerRepository=my-api", arguments);
        Assert.Contains("-p:ContainerImageTag=from-project", arguments);
        Assert.Contains("-p:Version=1.2.3", arguments);
    }

    [Fact]
    public async Task PublishContainer_runs_the_target_and_passes_options_through_real_msbuild()
    {
        WriteProject();
        var archive = _directory / "images, archived; releases" / "my image.tar.gz";
        var result = await Dotnet.PublishContainer(o => o.WithProperty("Version", "1.2.3")
            .WithProperty("enablesdkcontainersupport", "false") with
        {
            Project = "Test App.csproj",
            Configuration = "Release",
            Runtime = "linux-arm64",
            ContainerRepository = "team/my-api",
            ContainerRegistry = "localhost:5000",
            ContainerImageTags = ["1.2.3", "latest"],
            ContainerArchiveOutputPath = archive,
            AdditionalArguments = ["-p:CustomValue=kept"],
        }, workingDirectory: _directory, cancellationToken: TestContext.Current.CancellationToken);

        Assert.IsType<ShellExecuteSuccess>(result.Value);
        var output = File.ReadAllText(_directory / "properties.txt");
        Assert.Contains("enabled=true", output);
        Assert.Contains("configuration=Release", output);
        Assert.Contains("runtime=linux-arm64", output);
        Assert.Contains("repository=team/my-api", output);
        Assert.Contains("registry=localhost:5000", output);
        Assert.Contains("tag=1.2.3", output);
        Assert.Contains("tag=latest", output);
        Assert.Contains("archive=" + archive, output);
        Assert.Contains("version=1.2.3", output);
        Assert.Contains("custom=kept", output);
        Assert.Empty(Dotnet.PublishOptions.Default.ToArguments());
    }

    [Fact]
    public async Task PublishContainer_uses_working_directory_with_default_options()
    {
        WriteProject();

        var result = await Dotnet.PublishContainer(workingDirectory: _directory,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.IsType<ShellExecuteSuccess>(result.Value);
        Assert.Contains("enabled=true", File.ReadAllText(_directory / "properties.txt"));
    }

    [Fact]
    public async Task Ordinary_publish_does_not_invoke_the_container_target()
    {
        WriteProject();

        var result = await Dotnet.Publish(workingDirectory: _directory,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.IsType<ShellExecuteSuccess>(result.Value);
        Assert.False(File.Exists(_directory / "properties.txt"));
    }

    [Fact]
    public async Task PublishContainer_returns_a_failure_when_the_target_fails()
    {
        File.WriteAllText(_directory / "Test App.csproj", """
            <Project>
              <Target Name="Restore" />
              <Target Name="Publish" />
              <Target Name="PublishContainer"><Error Text="Container publish failed." /></Target>
            </Project>
            """);

        var result = await Dotnet.PublishContainer(workingDirectory: _directory,
            cancellationToken: TestContext.Current.CancellationToken);

        var failure = Assert.IsType<ShellExecuteFailure>(result.Value);
        Assert.Contains("Container publish failed.", failure.StandardOutput + failure.ErrorOutput);
    }

    [Fact]
    public async Task PublishContainer_honors_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Dotnet.PublishContainer(workingDirectory: _directory, cancellationToken: cancellation.Token));
    }

    private void WriteProject()
        => File.WriteAllText(_directory / "Test App.csproj", """
            <Project>
              <Target Name="Restore" />
              <Target Name="Publish" />
              <Target Name="PublishContainer">
                <ItemGroup>
                  <Tags Include="$(ContainerImageTags)" />
                  <OutputLines Include="enabled=$(EnableSdkContainerSupport)" />
                  <OutputLines Include="configuration=$(Configuration)" />
                  <OutputLines Include="runtime=$(RuntimeIdentifier)" />
                  <OutputLines Include="repository=$(ContainerRepository)" />
                  <OutputLines Include="registry=$(ContainerRegistry)" />
                  <OutputLines Include="@(Tags->'tag=%(Identity)')" />
                  <OutputLines Include="archive=$([MSBuild]::Escape('$(ContainerArchiveOutputPath)'))" />
                  <OutputLines Include="version=$(Version)" />
                  <OutputLines Include="custom=$(CustomValue)" />
                </ItemGroup>
                <WriteLinesToFile File="properties.txt" Lines="@(OutputLines)" Overwrite="true" />
              </Target>
            </Project>
            """);
}

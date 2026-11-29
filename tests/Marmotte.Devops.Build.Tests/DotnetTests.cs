using Xunit;
using Marmotte.Devops.DotnetCli;
using static Marmotte.Devops.Shell;

namespace Marmotte.Devops.Build.Tests;

public sealed class DotnetTests : IDisposable
{
    private readonly PathInfo _directory = Path.Combine(Path.GetTempPath(), "marmotte-" + Guid.NewGuid().ToString("N"));

    public DotnetTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Execute_runs_a_global_option()
    {
        var result = await Dotnet.ExecuteAsync("--version", cancellationToken: TestContext.Current.CancellationToken);

        var exitCode = Assert.IsType<ShellExecuteSuccess>(result.Value).ExitCode;
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task Command_runs_in_the_working_directory()
    {
        var result = await Dotnet.New.CreateAsync("globaljson", workingDirectory: _directory,
            cancellationToken: TestContext.Current.CancellationToken);

        var exitCode = Assert.IsType<ShellExecuteSuccess>(result.Value).ExitCode;
        Assert.Equal(0, exitCode);
        Assert.True((_directory / "global.json").IsFile);
    }

    [Fact]
    public async Task Failing_command_is_a_failure()
    {
        // No project or solution in an empty directory.
        var result = await Dotnet.BuildAsync(workingDirectory: _directory, cancellationToken: TestContext.Current.CancellationToken);

        Assert.IsType<ShellExecuteFailure>(result.Value);
    }

    [Fact]
    public async Task Missing_working_directory_is_not_started()
    {
        var result = await Dotnet.BuildAsync(workingDirectory: _directory / "missing",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.IsType<ShellExecuteNotStarted>(result.Value);
    }
}

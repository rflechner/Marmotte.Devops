using Xunit;

namespace Marmotte.Devops.Build.Tests;

public class ShellTests
{
    [Fact]
    public async Task Zero_exit_code_is_a_success()
    {
        var result = await Shell.Execute("dotnet", "--version");

        Assert.Equal(0, Assert.IsType<Shell.ShellExecuteSuccess>(result.Value).ExitCode);
    }

    [Fact]
    public async Task Non_zero_exit_code_is_a_failure()
    {
        var result = await Shell.Execute("dotnet", "marmotte-unknown-command");

        Assert.IsType<Shell.ShellExecuteFailure>(result.Value);
    }

    [Fact]
    public async Task Missing_executable_is_not_started()
    {
        var result = await Shell.Execute("marmotte-missing-executable");

        var notStarted = Assert.IsType<Shell.ShellExecuteNotStarted>(result.Value);
        Assert.Equal("marmotte-missing-executable", notStarted.Command);
        Assert.NotEmpty(notStarted.Reason);
    }

    [Fact]
    public async Task Argument_with_spaces_is_passed_as_a_single_argument()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Relies on the Unix `test` command.");

        var directory = Path.Combine(Path.GetTempPath(), "marmotte dir " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var result = await Shell.Execute("test", "-d", directory);

            Assert.Equal(0, Assert.IsType<Shell.ShellExecuteSuccess>(result.Value).ExitCode);
        }
        finally
        {
            Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task Runs_in_the_given_working_directory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Relies on the Unix `test` command.");

        PathInfo directory = Path.Combine(Path.GetTempPath(), "marmotte-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(directory / "marker.txt", "");
        try
        {
            var result = await Shell.Execute("test", ["-f", "marker.txt"], directory, TestContext.Current.CancellationToken);

            Assert.Equal(0, Assert.IsType<Shell.ShellExecuteSuccess>(result.Value).ExitCode);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Output_larger_than_the_pipe_buffer_does_not_block()
    {
        const int length = 1024 * 1024;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var result = OperatingSystem.IsWindows()
            ? await Shell.Execute("powershell.exe",
                ["-NoProfile", "-NonInteractive", "-Command", $"[Console]::Out.Write('o' * {length}); [Console]::Error.Write('e' * {length})"],
                cancellationToken: timeout.Token)
            : await Shell.Execute("bash",
                ["-c", $"head -c {length} /dev/zero | tr '\\0' o; head -c {length} /dev/zero | tr '\\0' e >&2"],
                cancellationToken: timeout.Token);

        var success = Assert.IsType<Shell.ShellExecuteSuccess>(result.Value);
        Assert.Equal(length, success.StandardOutput.Length);
        Assert.Equal(length, success.ErrorOutput.Length);
    }

    [Fact]
    public async Task Forwarded_output_is_still_captured()
    {
        var result = await Shell.Execute("dotnet", ["--version"],
            cancellationToken: TestContext.Current.CancellationToken, forwardOutput: true);

        var success = Assert.IsType<Shell.ShellExecuteSuccess>(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(success.StandardOutput));
    }

    [Fact]
    public async Task Cancellation_kills_the_process()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(1));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OperatingSystem.IsWindows()
            ? Shell.Execute("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", "Start-Sleep -Seconds 30"],
                cancellationToken: cancellation.Token)
            : Shell.Execute("sleep", ["30"], cancellationToken: cancellation.Token));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20), $"The command ran for {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task Canceled_token_does_not_start_the_process()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Shell.Execute("dotnet", ["--version"], cancellationToken: new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task Missing_working_directory_is_not_started()
    {
        PathInfo directory = Path.Combine(Path.GetTempPath(), "marmotte-missing-" + Guid.NewGuid().ToString("N"));

        var result = await Shell.Execute("dotnet", ["--version"], directory, TestContext.Current.CancellationToken);

        var notStarted = Assert.IsType<Shell.ShellExecuteNotStarted>(result.Value);
        Assert.Contains(directory.Value, notStarted.Reason);
    }
}

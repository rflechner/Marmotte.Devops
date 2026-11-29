using Xunit;
using static Marmotte.Devops.Build.Targets;

namespace Marmotte.Devops.Build.Tests;

// Targets are kept in a static registry: each test starts from an empty one.
// Tests of a class never run in parallel, and no other test class declares targets.
public sealed class TargetsTests : IDisposable
{
    private readonly List<string> _runs = [];

    public TargetsTests() => Targets.Clear();

    public void Dispose() => Targets.Clear();

    private void Recording(string name, IReadOnlyList<string>? dependsOn = null, Func<bool>? when = null)
        => Target(name, dependsOn ?? [], () => _runs.Add(name), when);

    [Fact]
    public async Task Dependencies_run_first_in_the_given_order()
    {
        Recording("Clean");
        Recording("Restore");
        Recording("Build", ["Clean", "Restore"]);

        Assert.Equal(0, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
        Assert.Equal(["Clean", "Restore", "Build"], _runs);
    }

    [Fact]
    public async Task Dependencies_can_be_declared_later_and_named_in_any_case()
    {
        Recording("Build", ["restore"]);
        Recording("Restore");

        Assert.Equal(0, await RunTargetAsync("build", TestContext.Current.CancellationToken));
        Assert.Equal(["Restore", "Build"], _runs);
    }

    [Fact]
    public async Task Shared_dependency_runs_once()
    {
        Recording("Restore");
        Recording("Build", ["Restore"]);
        Recording("Test", ["Restore", "Build"]);

        Assert.Equal(0, await RunTargetAsync("Test", TestContext.Current.CancellationToken));
        Assert.Equal(["Restore", "Build", "Test"], _runs);
    }

    [Fact]
    public async Task False_condition_skips_the_target_but_not_its_dependencies()
    {
        Recording("Pack");
        Recording("Publish", ["Pack"], when: () => false);

        Assert.Equal(0, await RunTargetAsync("Publish", TestContext.Current.CancellationToken));
        Assert.Equal(["Pack"], _runs);
    }

    [Fact]
    public async Task Condition_is_evaluated_after_the_dependencies()
    {
        Recording("Pack");
        Recording("Publish", ["Pack"], when: () => _runs.Contains("Pack"));

        Assert.Equal(0, await RunTargetAsync("Publish", TestContext.Current.CancellationToken));
        Assert.Equal(["Pack", "Publish"], _runs);
    }

    [Fact]
    public async Task Exception_fails_the_build_and_stops_later_targets()
    {
        // A lambda that only throws matches every action type, so the overload is chosen explicitly.
        Target("Build", (Action)(() => throw new InvalidOperationException("Broken build.")));
        Recording("Test", ["Build"]);

        Assert.Equal(1, await RunTargetAsync("Test", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Failed_shell_command_fails_the_build()
    {
        Target("Build", () => new Shell.ShellExecuteFailure(3, "", ""));

        Assert.Equal(1, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Successful_shell_command_succeeds()
    {
        Target("Build", () => new Shell.ShellExecuteSuccess(0, "", ""));

        Assert.Equal(0, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Asynchronous_action_runs_after_its_dependencies()
    {
        Recording("Restore");
        Target("Build", ["Restore"], async () =>
        {
            await Task.Yield();
            _runs.Add("Build");
        });

        Assert.Equal(0, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
        Assert.Equal(["Restore", "Build"], _runs);
    }

    [Fact]
    public async Task Asynchronous_failed_shell_command_fails_the_build()
    {
        Target("Build", () => Task.FromResult<Shell.ShellExecuteResult>(new Shell.ShellExecuteFailure(3, "", "")));
        Recording("Test", ["Build"]);

        Assert.Equal(1, await RunTargetAsync("Test", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Asynchronous_successful_shell_command_succeeds()
    {
        Target("Build", () => Task.FromResult<Shell.ShellExecuteResult>(new Shell.ShellExecuteSuccess(0, "", "")));

        Assert.Equal(0, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Action_receives_the_build_cancellation_token()
    {
        using var cancellation = new CancellationTokenSource();
        CancellationToken received = default;
        Target("Build", cancellationToken =>
        {
            received = cancellationToken;
            return Task.CompletedTask;
        });

        Assert.Equal(0, await RunTargetAsync("Build", cancellation.Token));
        Assert.Equal(cancellation.Token, received);
    }

    [Fact]
    public async Task Cancellation_stops_the_running_target_and_skips_the_next_ones()
    {
        using var cancellation = new CancellationTokenSource();
        Target("Build", async cancellationToken =>
        {
            _runs.Add("Build");
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        });
        Recording("Test", ["Build"]);

        Assert.Equal(1, await RunTargetAsync("Test", cancellation.Token));
        Assert.Equal(["Build"], _runs);
    }

    [Fact]
    public async Task Canceled_build_runs_nothing()
    {
        Recording("Build");

        Assert.Equal(1, await RunTargetAsync("Build", new CancellationToken(canceled: true)));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Target_option_selects_a_target_case_insensitively()
    {
        Recording("Build");
        Recording("Test", ["Build"]);
        Recording("Pack", ["Test"]);

        Assert.Equal(0, await RunTargetAsync(["--configuration", "Debug", "--target", "TEST"], "Pack", TestContext.Current.CancellationToken));
        Assert.Equal(["Build", "Test"], _runs);
    }

    [Fact]
    public async Task Default_target_runs_without_target_option()
    {
        Recording("Build");

        Assert.Equal(0, await RunTargetAsync(["--publish"], "Build", TestContext.Current.CancellationToken));
        Assert.Equal(["Build"], _runs);
    }

    [Fact]
    public async Task Unknown_target_fails_without_running_anything()
    {
        Recording("Build");

        Assert.Equal(1, await RunTargetAsync(["--target", "Missing"], "Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Target_option_without_name_fails()
    {
        Recording("Build");

        Assert.Equal(1, await RunTargetAsync(["--target"], "Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Duplicate_name_fails_without_running_anything()
    {
        Recording("Build");
        Recording("BUILD");

        Assert.Equal(1, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Unknown_dependency_in_any_target_fails_without_running_anything()
    {
        Recording("Build");
        Recording("Publish", ["Pakc"]);

        Assert.Equal(1, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Dependency_cycle_fails_without_running_anything()
    {
        Recording("Restore");
        Recording("Build", ["Restore", "Test"]);
        Recording("Test", ["Build"]);

        Assert.Equal(1, await RunTargetAsync("Restore", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Plan_option_runs_nothing()
    {
        Recording("Clean");
        Recording("Restore");
        Recording("Build", ["Clean", "Restore"]);
        Recording("Publish", ["Build"], when: () => true);

        Assert.Equal(0, await RunTargetAsync(["--plan"], "Publish", TestContext.Current.CancellationToken));
        Assert.Equal(0, await RunTargetAsync(["--target", "Build", "--plan"], "Publish", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Plan_option_reports_invalid_targets()
    {
        Recording("Build", ["Missing"]);

        Assert.Equal(1, await RunTargetAsync(["--plan"], "Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Plan_option_with_unknown_target_fails()
    {
        Recording("Build");

        Assert.Equal(1, await RunTargetAsync(["--plan", "--target", "Missing"], "Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Self_dependency_is_a_cycle()
    {
        Recording("Build", ["Build"]);

        Assert.Equal(1, await RunTargetAsync("Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }
}

using Spectre.Console;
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

        Assert.Equal(0, await RunTarget("Build", TestContext.Current.CancellationToken));
        Assert.Equal(["Clean", "Restore", "Build"], _runs);
    }

    [Fact]
    public async Task Dependencies_can_be_declared_later_and_named_in_any_case()
    {
        Recording("Build", ["restore"]);
        Recording("Restore");

        Assert.Equal(0, await RunTarget("build", TestContext.Current.CancellationToken));
        Assert.Equal(["Restore", "Build"], _runs);
    }

    [Fact]
    public async Task Shared_dependency_runs_once()
    {
        Recording("Restore");
        Recording("Build", ["Restore"]);
        Recording("Test", ["Restore", "Build"]);

        Assert.Equal(0, await RunTarget("Test", TestContext.Current.CancellationToken));
        Assert.Equal(["Restore", "Build", "Test"], _runs);
    }

    [Fact]
    public async Task False_condition_skips_the_target_but_not_its_dependencies()
    {
        Recording("Pack");
        Recording("Publish", ["Pack"], when: () => false);

        Assert.Equal(0, await RunTarget("Publish", TestContext.Current.CancellationToken));
        Assert.Equal(["Pack"], _runs);
    }

    [Fact]
    public async Task Condition_is_evaluated_after_the_dependencies()
    {
        Recording("Pack");
        Recording("Publish", ["Pack"], when: () => _runs.Contains("Pack"));

        Assert.Equal(0, await RunTarget("Publish", TestContext.Current.CancellationToken));
        Assert.Equal(["Pack", "Publish"], _runs);
    }

    [Fact]
    public async Task Exception_fails_the_build_and_stops_later_targets()
    {
        // A lambda that only throws matches every action type, so the overload is chosen explicitly.
        Target("Build", (Action)(() => throw new InvalidOperationException("Broken build.")));
        Recording("Test", ["Build"]);

        Assert.Equal(1, await RunTarget("Test", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Failed_shell_command_fails_the_build()
    {
        Target("Build", () => new Shell.ShellExecuteFailure(3, "", ""));

        Assert.Equal(1, await RunTarget("Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Successful_shell_command_succeeds()
    {
        Target("Build", () => new Shell.ShellExecuteSuccess(0, "", ""));

        Assert.Equal(0, await RunTarget("Build", TestContext.Current.CancellationToken));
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

        Assert.Equal(0, await RunTarget("Build", TestContext.Current.CancellationToken));
        Assert.Equal(["Restore", "Build"], _runs);
    }

    [Fact]
    public async Task Asynchronous_failed_shell_command_fails_the_build()
    {
        Target("Build", () => Task.FromResult<Shell.ShellExecuteResult>(new Shell.ShellExecuteFailure(3, "", "")));
        Recording("Test", ["Build"]);

        Assert.Equal(1, await RunTarget("Test", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Asynchronous_successful_shell_command_succeeds()
    {
        Target("Build", () => Task.FromResult<Shell.ShellExecuteResult>(new Shell.ShellExecuteSuccess(0, "", "")));

        Assert.Equal(0, await RunTarget("Build", TestContext.Current.CancellationToken));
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

        Assert.Equal(0, await RunTarget("Build", cancellation.Token));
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

        Assert.Equal(1, await RunTarget("Test", cancellation.Token));
        Assert.Equal(["Build"], _runs);
    }

    [Fact]
    public async Task Canceled_build_runs_nothing()
    {
        Recording("Build");

        Assert.Equal(1, await RunTarget("Build", new CancellationToken(canceled: true)));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Target_option_selects_a_target_case_insensitively()
    {
        Recording("Build");
        Recording("Test", ["Build"]);
        Recording("Pack", ["Test"]);

        Assert.Equal(0, await RunTarget(["--configuration", "Debug", "--target", "TEST"], "Pack", TestContext.Current.CancellationToken));
        Assert.Equal(["Build", "Test"], _runs);
    }

    [Fact]
    public async Task Default_target_runs_without_target_option()
    {
        Recording("Build");

        Assert.Equal(0, await RunTarget(["--publish"], "Build", TestContext.Current.CancellationToken));
        Assert.Equal(["Build"], _runs);
    }

    [Fact]
    public async Task Unknown_target_fails_without_running_anything()
    {
        Recording("Build");

        Assert.Equal(1, await RunTarget(["--target", "Missing"], "Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Target_option_without_name_fails()
    {
        Recording("Build");

        Assert.Equal(1, await RunTarget(["--target"], "Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Duplicate_name_fails_without_running_anything()
    {
        Recording("Build");
        Recording("BUILD");

        Assert.Equal(1, await RunTarget("Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Unknown_dependency_in_any_target_fails_without_running_anything()
    {
        Recording("Build");
        Recording("Publish", ["Pakc"]);

        Assert.Equal(1, await RunTarget("Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Dependency_cycle_fails_without_running_anything()
    {
        Recording("Restore");
        Recording("Build", ["Restore", "Test"]);
        Recording("Test", ["Build"]);

        Assert.Equal(1, await RunTarget("Restore", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Plan_option_runs_nothing()
    {
        Recording("Clean");
        Recording("Restore");
        Recording("Build", ["Clean", "Restore"]);
        Recording("Publish", ["Build"], when: () => true);

        Assert.Equal(0, await RunTarget(["--plan"], "Publish", TestContext.Current.CancellationToken));
        Assert.Equal(0, await RunTarget(["--target", "Build", "--plan"], "Publish", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Plan_option_reports_invalid_targets()
    {
        Recording("Build", ["Missing"]);

        Assert.Equal(1, await RunTarget(["--plan"], "Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Plan_option_with_unknown_target_fails()
    {
        Recording("Build");

        Assert.Equal(1, await RunTarget(["--plan", "--target", "Missing"], "Build", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task No_deps_option_runs_the_target_alone()
    {
        Recording("Clean");
        Recording("Build", ["Clean"]);
        Recording("Test", ["Build"]);
        Recording("Pack", ["Test"]);

        Assert.Equal(0, await RunTarget(["--target", "Test", "--no-deps"], "Pack", TestContext.Current.CancellationToken));
        Assert.Equal(["Test"], _runs);
    }

    [Fact]
    public async Task No_deps_option_applies_to_the_default_target()
    {
        Recording("Build");
        Recording("Test", ["Build"]);

        Assert.Equal(0, await RunTarget(["--no-deps"], "Test", TestContext.Current.CancellationToken));
        Assert.Equal(["Test"], _runs);
    }

    [Fact]
    public async Task Skipping_dependencies_still_evaluates_the_condition()
    {
        Recording("Pack");
        Recording("Publish", ["Pack"], when: () => false);

        Assert.Equal(0, await RunTarget("Publish", skipDependencies: true, TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Skipping_dependencies_still_checks_every_target()
    {
        Recording("Build");
        Recording("Publish", ["Pakc"]);

        Assert.Equal(1, await RunTarget("Build", skipDependencies: true, TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Failure_without_dependencies_fails_the_build()
    {
        Recording("Build");
        Target("Test", ["Build"], (Action)(() => throw new InvalidOperationException("Broken tests.")));

        Assert.Equal(1, await RunTarget("Test", skipDependencies: true, TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Plan_option_with_no_deps_runs_nothing()
    {
        Recording("Build");
        Recording("Test", ["Build"]);

        Assert.Equal(0, await RunTarget(["--plan", "--no-deps"], "Test", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Self_dependency_is_a_cycle()
    {
        Recording("Build", ["Build"]);

        Assert.Equal(1, await RunTarget("Build", TestContext.Current.CancellationToken));
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task Target_boundaries_are_visible_before_actions_and_the_next_target()
    {
        using var output = new BufferedConsoleWriter();
        var console = CreateConsole(output);
        Target("Build", () =>
        {
            Assert.Contains("Targets: Build -> Test", output.Output);
            Assert.Contains("1/2 | Build", output.Output);
            console.WriteLine("Build action output");
        });
        Target("Test", ["Build"], () =>
        {
            Assert.Contains("Build action output", output.Output);
            Assert.Contains("Succeeded  Build", output.Output);
            Assert.Contains("2/2 | Test", output.Output);
        });

        Assert.Equal(0, await Targets.RunTargetAsync("Test", false, TestContext.Current.CancellationToken, console));
        Assert.Contains("Succeeded  Test", output.Output);
        Assert.Contains("Build succeeded", output.Output);
    }

    [Fact]
    public async Task Progress_reports_each_transition_without_running_unreached_targets()
    {
        const string key = "MARMOTTE_TARGET_PROGRESS";
        var previous = Environment.GetEnvironmentVariable(key);
        var file = Path.GetTempFileName();
        try
        {
            Environment.SetEnvironmentVariable(key, file);
            Target("Restore", () => _runs.Add(Environment.GetEnvironmentVariable(key) ?? "unset"));
            Recording("Optional", when: () => false);
            Target("Compile", ["Restore", "Optional"], (Action)(() => throw new InvalidOperationException("Build error.")));
            Recording("Publish", ["Compile"]);

            Assert.Equal(1, await RunTarget("Publish", TestContext.Current.CancellationToken));
            Assert.Equal(["unset"], _runs);
            var events = File.ReadAllLines(file).Select(line =>
            {
                using var json = System.Text.Json.JsonDocument.Parse(line);
                var value = json.RootElement;
                var status = value.GetProperty("status").GetString();
                var duration = value.GetProperty("durationMs");
                if (status is "Running" or "Skipped")
                    Assert.Equal(System.Text.Json.JsonValueKind.Null, duration.ValueKind);
                else
                    Assert.True(duration.GetDouble() >= 0);
                return (value.GetProperty("name").GetString(), status);
            });
            Assert.Equal([
                ("Restore", "Running"), ("Restore", "Succeeded"),
                ("Optional", "Running"), ("Optional", "Skipped"),
                ("Compile", "Running"), ("Compile", "Failed")
            ], events);
        }
        finally
        {
            Environment.SetEnvironmentVariable(key, previous);
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Summary_distinguishes_skipped_failed_and_unreached_targets()
    {
        using var output = new BufferedConsoleWriter();
        var console = CreateConsole(output);
        Recording("Restore");
        Recording("Optional[step]", when: () => false);
        Target("Compile", ["Restore", "Optional[step]"], (Action)(() => throw new InvalidOperationException("Build error.")));
        Recording("Publish", ["Compile"]);

        Assert.Equal(1, await Targets.RunTargetAsync("Publish", false, TestContext.Current.CancellationToken, console));
        Assert.Equal(["Restore"], _runs);
        var text = output.Output;
        Assert.Contains("1/4", text);
        Assert.Contains("3/4", text);
        Assert.DoesNotContain("4/4", text);
        Assert.Contains("condition not met", text);
        Assert.Contains("Build error.", text);
        var summary = text[text.IndexOf("Build failed", StringComparison.Ordinal)..];
        Assert.Matches(@"Restore\s+Succeeded\s+\S+", summary);
        Assert.Matches(@"Optional\[step\]\s+Skipped\s+-", summary);
        Assert.Matches(@"Compile\s+Failed\s+\S+", summary);
        Assert.Matches(@"Publish\s+Not run\s+-", summary);
        Assert.DoesNotContain('\u001b', text);
    }

    [Fact]
    public async Task Cancellation_is_reported_even_when_the_action_returns_normally()
    {
        using var output = new BufferedConsoleWriter();
        var console = CreateConsole(output);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Target("Build", () => cancellation.Cancel());
        Recording("Publish", ["Build"]);

        Assert.Equal(1, await Targets.RunTargetAsync("Publish", false, cancellation.Token, console));
        Assert.Empty(_runs);
        var text = output.Output;
        var summary = text[text.IndexOf("Build canceled", StringComparison.Ordinal)..];
        Assert.Matches(@"Build\s+Canceled\s+\S+", summary);
        Assert.Matches(@"Publish\s+Not run\s+-", summary);
        Assert.DoesNotContain("Build succeeded", text);
    }

    private static IAnsiConsole CreateConsole(TextWriter output)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors, Interactive = InteractionSupport.No,
            // CI enrichers override explicit ANSI and interaction settings.
            Enrichment = new() { UseDefaultEnrichers = false },
        });
        console.Profile.Width = 80;
        console.Profile.Capabilities.Unicode = false;
        return console;
    }
}

using System.Runtime.CompilerServices;
using System.Text.Json;
using Marmotte.Devops.DotnetCli;
using Marmotte.Devops.DotnetCli.Testing;
using Spectre.Console;
using Xunit;

namespace Marmotte.Devops.Build.Tests;

public sealed class TestProgressTests
{
    private static readonly string AssemblyPath = Path.GetFullPath("Example.Tests.dll");

    [Fact]
    public void Repeated_results_and_retries_replace_the_previous_state()
    {
        var state = new TestProgressState();
        state.SetDiscovery(new([AssemblyPath], [TestProgressState.Key(AssemblyPath, "arm64", "one", "failure")]));
        state.Update(new(AssemblyPath, "arm64", "one", "running", "failure"));
        state.Update(new(AssemblyPath, "arm64", "one", "failed", "failure", "details"));
        state.Update(new(AssemblyPath, "arm64", "one", "failed", "failure", "details"));
        Assert.Equal(1, state.Snapshot().Failed);
        state.Update(new(AssemblyPath, "arm64", "one", "running", "failure"));
        Assert.Equal(new Dotnet.TestProgress(1, 0, 0, 0, 1, 0), state.Snapshot());
        state.Update(new(AssemblyPath, "arm64", "one", "passed", "failure"));
        Assert.Equal(new Dotnet.TestProgress(1, 1, 0, 0, 0, 0), state.Snapshot());
        Assert.Empty(state.Failures);
    }

    [Fact]
    public void New_cases_invalidate_the_total_and_module_identifiers_do_not_collide()
    {
        var state = new TestProgressState();
        state.SetDiscovery(new([AssemblyPath], [TestProgressState.Key(AssemblyPath, "arm64", "one")]));
        state.Update(new(AssemblyPath, "arm64", "one", "passed"));
        state.Update(new(AssemblyPath, "x64", "one", "skipped"));
        state.Update(new(Path.GetFullPath("Other.Tests.dll"), "arm64", "one", "failed"));
        Assert.Equal(new Dotnet.TestProgress(null, 1, 1, 1, 0, 0), state.Snapshot());
    }

    [Fact]
    public void Discovery_reads_versioned_JSON_and_rejects_unrecognized_output()
    {
        var json = JsonSerializer.Serialize(new
        {
            version = "1.0",
            testContainers = new[] { new { assemblyPath = AssemblyPath, architecture = "arm64", tests = new[] { new { uid = "id" } } } },
        });
        var discovery = Assert.IsType<TestDiscovery>(TestDiscovery.Parse(json));
        Assert.Single(discovery.Tests);
        Assert.Equal([AssemblyPath], discovery.Assemblies);
        var withWarnings = Assert.IsType<TestDiscovery>(TestDiscovery.Parse("warning: build diagnostic\n" + json));
        Assert.Equal("warning: build diagnostic\n", withWarnings.BuildOutput);
        Assert.Null(TestDiscovery.Parse(json.Replace("1.0", "2.0")));
        Assert.Null(TestDiscovery.Parse("human-readable output"));
        Assert.Null(TestDiscovery.Parse("{\"version\":\"1.0\"}"));
    }

    [Fact]
    public void Event_reader_waits_for_a_complete_JSON_line()
    {
        using var session = new TestProgressSession();
        var state = new TestProgressState();
        var path = Path.Combine(session.DirectoryPath, "host.jsonl");
        var line = JsonSerializer.Serialize(new TestProgressEvent(AssemblyPath, "arm64", "id", "passed"));
        File.WriteAllText(path, line[..15]);
        session.Drain(state);
        Assert.Equal(0, state.Snapshot().Completed);
        File.AppendAllText(path, line[15..] + "\n");
        session.Drain(state);
        Assert.Equal(1, state.Snapshot().Passed);
        session.Drain(state);
        Assert.Equal(1, state.Snapshot().Passed);
    }

    [Fact]
    public void Summary_prints_every_failure_as_literal_text_and_charts_final_results()
    {
        var state = new TestProgressState();
        state.Update(new(AssemblyPath, "arm64", "one", "failed", "Theory([red])", "Expected [1], got [2]"));
        state.Update(new(AssemblyPath, "arm64", "two", "failed", "Another failure", "second error"));
        state.Update(new(AssemblyPath, "arm64", "three", "passed"));
        using var output = new BufferedConsoleWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors,
            // CI enrichers override explicit ANSI and interaction settings.
            Enrichment = new() { UseDefaultEnrichers = false },
        });
        Dotnet.WriteTestSummary(console, state);
        var text = output.Output;
        Assert.Contains("Theory([red])", text);
        Assert.Contains("Expected [1], got [2]", text);
        Assert.Contains("Another failure", text);
        Assert.Contains("second error", text);
        Assert.Contains("Test results", text);
        Assert.Contains("Passed", text);
        Assert.Contains("Failed", text);
        Assert.Contains("Skipped", text);
    }

    [Fact]
    public void Non_execution_commands_and_opt_out_bypass_progress()
    {
        Assert.True(Dotnet.BypassesTestProgress(new() { NoProgress = true }));
        Assert.True(Dotnet.BypassesTestProgress(new() { ListTests = "json" }));
        Assert.True(Dotnet.BypassesTestProgress(new() { AdditionalArguments = ["--help"] }));
        Assert.False(Dotnet.BypassesTestProgress(new()));
        Assert.Empty((new Dotnet.TestOptions { OnProgress = _ => { } }).ToArguments());
    }

    [Fact]
    public async Task Real_MTP_run_reports_live_results_dynamic_cases_and_cleans_up_on_cancellation()
    {
        var directory = Directory.CreateTempSubdirectory("marmotte-progress-fixture-");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        try
        {
            File.Copy(Path.Combine(RepositoryRoot(), "Directory.Packages.props"), Path.Combine(directory.FullName, "Directory.Packages.props"));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "global.json"),
                """{"test":{"runner":"Microsoft.Testing.Platform"}}""", ct);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "Fixture.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>
                    <NuGetAudit>false</NuGetAudit>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="xunit.v3" />
                    <PackageReference Include="Microsoft.Testing.Platform" />
                  </ItemGroup>
                </Project>
                """, ct);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "Tests.cs"), """
                using Xunit;
                public class FixtureTests
                {
                    [Fact] public async Task Stable_pass() { await Task.Delay(750); }
                    [Fact] public void Stable_fail() { Assert.Fail("Expected failure [details]"); }
                    [Fact(Skip = "fixture skip")] public void Stable_skip() { }
                    [Theory(DisableDiscoveryEnumeration = true)]
                    [InlineData(1)] [InlineData(2)]
                    public async Task Dynamic(int value) { await Task.Delay(100); Assert.True(value > 0); }
                    [Fact] public async Task Cancellable() { await Task.Delay(30000); }
                }
                """, ct);

            var snapshots = new List<Dotnet.TestProgress>();
            using var output = new BufferedConsoleWriter();
            var redirectedConsole = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No, Interactive = InteractionSupport.No,
                ColorSystem = ColorSystemSupport.NoColors,
                Enrichment = new() { UseDefaultEnrichers = false },
            });
            redirectedConsole.Profile.Width = 160;
            var liveOutputSeen = false;
            var result = await Dotnet.RunTestAsync(o => o with
            {
                Project = "Fixture.csproj", NoAnsi = true,
                AdditionalArguments = ["--filter-method", "*Stable*"],
                OnProgress = snapshot =>
                {
                    snapshots.Add(snapshot);
                    Assert.Contains($"Tests {snapshot.Completed}/{snapshot.Total}", output.Output);
                    if (snapshot.Running > 0)
                    {
                        liveOutputSeen = true;
                        Assert.Contains($"Running {snapshot.Running}", output.Output);
                        Assert.DoesNotContain("Test results", output.Output);
                    }
                },
            }, directory.FullName, ct, redirectedConsole);
            var failure = Assert.IsType<Shell.ShellExecuteFailure>(result.Value);
            Assert.True(liveOutputSeen);
            Assert.Contains("Test results", output.Output);
            Assert.DoesNotContain('\u001b', output.Output);
            Assert.Contains("Stable_fail", failure.StandardOutput);
            Assert.Contains("warning xUnit1051", failure.StandardOutput);
            Assert.Contains(snapshots, snapshot => snapshot.Running > 0 && snapshot.Completed < 3);
            Assert.Equal(new Dotnet.TestProgress(3, 1, 1, 1, 0, 0), snapshots[^1]);
            Assert.Empty(directory.EnumerateFiles("*.testingplatformextensions.json", SearchOption.AllDirectories));

            snapshots.Clear();
            using var interactiveOutput = new StringWriter();
            var interactiveConsole = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(interactiveOutput), Ansi = AnsiSupport.Yes,
                Interactive = InteractionSupport.Yes,
                // CI enrichers override explicit ANSI and interaction settings.
                Enrichment = new() { UseDefaultEnrichers = false },
            });
            interactiveConsole.Profile.Width = 120;
            interactiveConsole.Profile.Height = 30;
            var dynamicResult = await Dotnet.RunTestAsync(o => o with
            {
                Project = "Fixture.csproj", NoBuild = true,
                AdditionalArguments = ["--filter-method", "*Dynamic*"], OnProgress = snapshots.Add,
            }, directory.FullName, ct, interactiveConsole);
            Assert.IsType<Shell.ShellExecuteSuccess>(dynamicResult.Value);
            Assert.Equal(2, snapshots[^1].Passed);
            Assert.Null(snapshots[^1].Total);
            Assert.Equal(0, snapshots[^1].Running);
            Assert.Contains("Discovering tests", interactiveOutput.ToString());
            Assert.Contains("2/?", interactiveOutput.ToString());

            using var cancelRun = CancellationTokenSource.CreateLinkedTokenSource(ct);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Dotnet.Test(o => o with
            {
                Project = "Fixture.csproj", NoBuild = true, NoAnsi = true,
                AdditionalArguments = ["--filter-method", "*Cancellable*"],
                OnProgress = snapshot => { if (snapshot.Running > 0) cancelRun.Cancel(); },
            }, directory.FullName, cancelRun.Token));
            Assert.Empty(directory.EnumerateFiles("*.testingplatformextensions.json", SearchOption.AllDirectories));
        }
        finally { directory.Delete(recursive: true); }
    }

    private static string RepositoryRoot([CallerFilePath] string file = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}

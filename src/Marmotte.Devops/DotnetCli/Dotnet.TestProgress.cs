using System.Collections.Concurrent;
using System.Text;
using Marmotte.Devops.DotnetCli.Testing;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Marmotte.Devops.DotnetCli;

public static partial class Dotnet
{
    /// <summary>A snapshot of unique test cases, aggregated across test assemblies and architectures.</summary>
    /// <param name="Total">The discovered total, or null when it is unknown or execution changes the discovered cases.</param>
    /// <param name="Passed">Tests whose latest result passed.</param>
    /// <param name="Failed">Tests whose latest result failed, errored, or timed out.</param>
    /// <param name="Skipped">Skipped tests.</param>
    /// <param name="Running">Tests currently running, including pending retries.</param>
    /// <param name="Cancelled">Tests that reported a cancellation result.</param>
    public sealed record TestProgress(int? Total, int Passed, int Failed, int Skipped, int Running, int Cancelled)
    {
        /// <summary>The number of test cases with a terminal result.</summary>
        public int Completed => Passed + Failed + Skipped + Cancelled;
    }

    public sealed partial record TestOptions
    {
        /// <summary>
        /// Receives serialized progress snapshots during a supported MTP run, including when output is redirected.
        /// Requires .NET 11 and MTP 2.5 or later in the 2.x series. No callbacks are made with NoProgress,
        /// discovery-only commands, or unsupported test hosts. This callback runs synchronously; it should not throw.
        /// </summary>
        public Action<TestProgress>? OnProgress { get; init; }
    }

    private static readonly SemaphoreSlim TestDisplayLock = new(1, 1);

    internal static async Task<Shell.ShellExecuteResult> RunTestAsync(
        Func<TestOptions, TestOptions>? configure, PathInfo? workingDirectory, CancellationToken cancellationToken,
        IAnsiConsole? console = null)
    {
        var options = configure is null ? TestOptions.Default : configure(TestOptions.Default);
        if (BypassesTestProgress(options))
            return await Execute("test", options.ToArguments(), workingDirectory, cancellationToken);

        var state = new TestProgressState();
        console ??= AnsiConsole.Console;
        var interactive = console.Profile.Capabilities.Interactive && console.Profile.Capabilities.Ansi && !options.NoAnsi;
        if (interactive)
            await TestDisplayLock.WaitAsync(cancellationToken);
        try
        {
            try
            {
                if (!interactive)
                    return await RunTestWithProgressAsync(options, workingDirectory, cancellationToken, state, console, null);
                return await console.Progress().AutoClear(true).AutoRefresh(false).HideCompleted(false)
                    .Columns(new TestActivityColumn(), new TaskDescriptionColumn(), new ElapsedTimeColumn())
                    .StartAsync(async context =>
                    {
                        var task = context.AddTask("Discovering tests", maxValue: 1);
                        task.IsIndeterminate = true;
                        return await RunTestWithProgressAsync(options, workingDirectory, cancellationToken, state, console, task, context.Refresh);
                    });
            }
            finally { WriteTestSummary(console, state); }
        }
        finally
        {
            if (interactive)
                TestDisplayLock.Release();
        }
    }

    internal static bool BypassesTestProgress(TestOptions options)
        => options.NoProgress || options.ListTests is not null || options.ListDevices || options.AdditionalArguments.Any(argument =>
            argument is "--help" or "-h" or "-?" or "--info" or "--list-tests" or "--list-devices" or "--no-progress"
            || argument.StartsWith("--list-tests=", StringComparison.Ordinal));

    private static async Task<Shell.ShellExecuteResult> RunTestWithProgressAsync(
        TestOptions options, PathInfo? workingDirectory, CancellationToken cancellationToken,
        TestProgressState state, IAnsiConsole console, ProgressTask? task, Action? refresh = null)
    {
        var discoveryOptions = options with { ListTests = "json", NoAnsi = true, NoProgress = true };
        var discoveryResult = await RunTestProcessAsync(["test", .. discoveryOptions.ToArguments()],
            workingDirectory, cancellationToken, console, refresh, captureOnly: true);
        var discovery = discoveryResult is Shell.ShellExecuteSuccess success ? TestDiscovery.Parse(success.StandardOutput) : null;
        if (discovery is null || !TestProgressSession.Supports(discovery))
        {
            console.MarkupLine("[grey]Live test counters unavailable: JSON discovery and MTP 2.5 are required. Running tests normally.[/]");
            FlushTestOutput(console);
            if (task is not null)
                task.Description = "Running tests";
            return await RunTestProcessAsync(["test", .. options.ToArguments()], workingDirectory, cancellationToken, console, refresh);
        }

        using var session = new TestProgressSession();
        var discoveryError = ((Shell.ShellExecuteSuccess)discoveryResult.Value).ErrorOutput;
        console.Write(new Text(discovery.BuildOutput));
        console.Write(new Text(discoveryError));
        FlushTestOutput(console);
        try { session.Install(discovery); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            console.MarkupLine("[grey]Live test counters unavailable: the test output directory is not writable. Running tests normally.[/]");
            FlushTestOutput(console);
            return await RunTestProcessAsync(["test", .. options.ToArguments()], workingDirectory, cancellationToken, console, refresh);
        }
        state.SetDiscovery(discovery);
        TestProgress? lastReported = null;
        Report();
        var runOptions = options with
        {
            // Discovery already built exactly this selection. Keep the same filters and run the compiled tests once.
            NoBuild = true,
            NoAnsi = true,
            NoProgress = true,
            Environment = options.Environment.SetItem("MARMOTTE_TEST_PROGRESS_DIRECTORY", session.DirectoryPath),
            AdditionalArguments = options.AdditionalArguments.Contains("--enable-dynamic-extensions")
                ? options.AdditionalArguments
                : ["--enable-dynamic-extensions", .. options.AdditionalArguments],
        };
        var result = await RunTestProcessAsync(["test", .. runOptions.ToArguments()], workingDirectory, cancellationToken,
            console, refresh, poll: () => { session.Drain(state); Report(); });
        return result switch
        {
            Shell.ShellExecuteSuccess completed => completed with
            {
                StandardOutput = discovery.BuildOutput + completed.StandardOutput,
                ErrorOutput = discoveryError + completed.ErrorOutput,
            },
            Shell.ShellExecuteFailure completed => completed with
            {
                StandardOutput = discovery.BuildOutput + completed.StandardOutput,
                ErrorOutput = discoveryError + completed.ErrorOutput,
            },
            _ => result,
        };

        void Report()
        {
            var snapshot = state.Snapshot();
            if (task is not null)
            {
                task.IsIndeterminate = snapshot.Total is null or 0;
                task.MaxValue = Math.Max(1, snapshot.Total ?? 1);
                task.Value = snapshot.Total is null ? 0 : snapshot.Completed;
                task.Description = $"Tests {snapshot.Completed}/{snapshot.Total?.ToString() ?? "?"}"
                    + $"  [green]Passed {snapshot.Passed}[/]  [red]Failed {snapshot.Failed}[/]"
                    + $"  [yellow]Skipped {snapshot.Skipped}[/]  Running {snapshot.Running}";
            }
            if (snapshot != lastReported)
            {
                lastReported = snapshot;
                if (task is null)
                {
                    console.WriteLine($"Tests {snapshot.Completed}/{snapshot.Total?.ToString() ?? "?"}"
                        + $"  Passed {snapshot.Passed}  Failed {snapshot.Failed}"
                        + $"  Skipped {snapshot.Skipped}  Running {snapshot.Running}  Cancelled {snapshot.Cancelled}");
                    FlushTestOutput(console);
                }
                options.OnProgress?.Invoke(snapshot);
            }
        }
    }

    private static async Task<Shell.ShellExecuteResult> RunTestProcessAsync(
        IReadOnlyCollection<string> arguments, PathInfo? workingDirectory, CancellationToken cancellationToken,
        IAnsiConsole console, Action? refresh, Action? poll = null, bool captureOnly = false)
    {
        // Spectre live rendering is not thread-safe. Pipe readers only enqueue output; this loop owns
        // console writes, task updates and refreshes, including during discovery and on cancellation.
        var output = new ConcurrentQueue<(string Text, bool IsError)>();
        var standardOutput = new StringBuilder();
        var errorOutput = new StringBuilder();
        using var processCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var execution = captureOnly
            ? Shell.Execute("dotnet", arguments, workingDirectory, processCancellation.Token)
            : Shell.ExecuteCaptured("dotnet", arguments,
                text => output.Enqueue((text, false)), text => output.Enqueue((text, true)), workingDirectory, processCancellation.Token);
        try
        {
            while (!execution.IsCompleted)
            {
                await Task.WhenAny(execution, Task.Delay(100, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
                UpdateDisplay();
            }
            return await execution;
        }
        finally
        {
            // Stop the child before removing its event files if a callback or rendering fails.
            await processCancellation.CancelAsync();
            try { await execution; }
            catch (OperationCanceledException) { }
            UpdateDisplay(flush: true);
        }

        void UpdateDisplay(bool flush = false)
        {
            while (output.TryDequeue(out var chunk))
            {
                var buffer = chunk.IsError ? errorOutput : standardOutput;
                buffer.Append(chunk.Text);
                var end = chunk.Text.LastIndexOf('\n');
                if (end < 0)
                    continue;
                var length = buffer.Length - chunk.Text.Length + end + 1;
                console.Write(new Text(buffer.ToString(0, length)));
                buffer.Remove(0, length);
            }
            if (flush)
            {
                foreach (var buffer in new[] { standardOutput, errorOutput })
                {
                    if (buffer.Length > 0)
                        console.Write(new Text(buffer + Environment.NewLine));
                    buffer.Clear();
                }
            }
            poll?.Invoke();
            refresh?.Invoke();
            FlushTestOutput(console);
        }
    }

    internal static void WriteTestSummary(IAnsiConsole console, TestProgressState state)
    {
        if (!state.HasEvents)
            return;
        var snapshot = state.Snapshot();
        console.WriteLine();
        foreach (var failure in state.Failures)
        {
            console.MarkupLine($"[red bold]Failed:[/] {Markup.Escape(failure.DisplayName ?? failure.Uid)}");
            console.WriteLine($"  {Path.GetFileName(failure.Assembly)} ({failure.Architecture})");
            if (!string.IsNullOrEmpty(failure.Error))
                console.Write(new Text(failure.Error + Environment.NewLine));
        }
        var chart = new BarChart().Width(60).Label("[bold]Test results[/]").LeftAlignLabel()
            .AddItem("Passed", snapshot.Passed, Color.Green)
            .AddItem("Failed", snapshot.Failed, Color.Red)
            .AddItem("Skipped", snapshot.Skipped, Color.Yellow);
        if (snapshot.Cancelled > 0)
            chart.AddItem("Cancelled", snapshot.Cancelled, Color.Grey);
        console.Write(chart);
        if (snapshot.Running > 0 || snapshot.Total is { } total && snapshot.Completed < total)
            console.WriteLine($"Partial results: {snapshot.Completed} completed; the run ended before all tests reported a result.");
        FlushTestOutput(console);
    }

    private static void FlushTestOutput(IAnsiConsole console)
    {
        console.Profile.Out.Writer.Flush();
        Console.Out.Flush();
        Console.Error.Flush();
    }

    private sealed class TestActivityColumn : ProgressColumn
    {
        private readonly SpinnerColumn _spinner = new(Spinner.Known.Dots);
        private readonly ProgressBarColumn _bar = new();
        public override IRenderable Render(RenderOptions options, ProgressTask task, TimeSpan deltaTime)
            => task.IsIndeterminate ? _spinner.Render(options, task, deltaTime) : _bar.Render(options, task, deltaTime);
    }
}

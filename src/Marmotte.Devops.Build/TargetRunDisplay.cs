using System.Globalization;
using System.Text.Json;
using Spectre.Console;

namespace Marmotte.Devops.Build;

internal enum TargetRunStatus { NotRun, Succeeded, Skipped, Failed, Canceled }

// Render only between actions, leaving the terminal available for command output and nested live displays.
internal sealed class TargetRunDisplay(IAnsiConsole console, IReadOnlyList<string> names)
{
    private readonly string? _progressFile = TakeProgressFile();

    // Consume the opt-in once so child builds cannot report into their parent's plan.
    private static string? TakeProgressFile()
    {
        const string key = "MARMOTTE_TARGET_PROGRESS";
        var file = Environment.GetEnvironmentVariable(key);
        if (file is not null)
            Environment.SetEnvironmentVariable(key, null);
        return file;
    }

    private void Report(int index, string status, TimeSpan? duration = null)
    {
        if (string.IsNullOrEmpty(_progressFile)) return;
        try
        {
            // The editor owns the file. Do not recreate it if the session has ended.
            using var stream = File.Open(_progressFile, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(0, SeekOrigin.End);
            using var writer = new StreamWriter(stream);
            writer.WriteLine(JsonSerializer.Serialize(new { name = names[index], status, durationMs = duration?.TotalMilliseconds }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Progress reporting must never change the outcome of a build.
        }
    }

    private readonly TargetRunStatus[] _statuses = new TargetRunStatus[names.Count];
    private readonly TimeSpan?[] _durations = new TimeSpan?[names.Count];
    private string Separator => console.Profile.Capabilities.Unicode ? " · " : " | ";

    internal void ShowPlan(IReadOnlyList<string> skippedDependencies)
    {
        var arrow = console.Profile.Capabilities.Unicode ? " → " : " -> ";
        console.MarkupLine($"[grey]Targets:[/] {Markup.Escape(string.Join(arrow, names))}");
        if (skippedDependencies.Count > 0)
            console.MarkupLine($"[grey]Skipping dependencies: {Markup.Escape(string.Join(", ", skippedDependencies))}.[/]");
        FlushOutput();
    }

    internal void Start(int index)
    {
        Report(index, "Running");
        console.WriteLine();
        WriteRule($"[grey]{index + 1}/{names.Count}[/]{Separator}[bold cyan1]{Markup.Escape(names[index])}[/]");
        console.WriteLine();
        FlushOutput();
    }

    internal void Complete(int index, TargetRunStatus status, TimeSpan? duration = null)
    {
        Report(index, status.ToString(), duration);
        _statuses[index] = status;
        _durations[index] = duration;
        var detail = status == TargetRunStatus.Skipped ? "condition not met" : FormatDuration(duration);
        console.WriteLine();
        console.MarkupLine($"  {StatusMarkup(status)}  [bold]{Markup.Escape(names[index])}[/][grey]{Separator}{detail}[/]");
        FlushOutput();
    }

    internal void Summary(TargetRunStatus outcome, TimeSpan elapsed)
    {
        var (label, color) = outcome switch
        {
            TargetRunStatus.Failed => ("Build failed", "red"),
            TargetRunStatus.Canceled => ("Build canceled", "yellow"),
            _ => ("Build succeeded", "green"),
        };
        console.WriteLine();
        WriteRule($"[bold {color}]{label}[/][grey]{Separator}{FormatDuration(elapsed)}[/]");
        console.WriteLine();

        var table = new Table().Border(TableBorder.Simple).BorderColor(Color.Grey)
            .AddColumn(new TableColumn("[grey]Target[/]"))
            .AddColumn(new TableColumn("[grey]Status[/]"))
            .AddColumn(new TableColumn("[grey]Duration[/]") { Alignment = Justify.Right, NoWrap = true });
        for (var index = 0; index < names.Count; index++)
            table.AddRow(new Text(names[index]), new Markup(StatusMarkup(_statuses[index])),
                new Text(FormatDuration(_durations[index]), new Style(Color.Grey)));
        console.Write(table);
        console.WriteLine();
        FlushOutput();
    }

    private void FlushOutput()
    {
        console.Profile.Out.Writer.Flush();
        Console.Out.Flush();
        Console.Error.Flush();
    }

    private void WriteRule(string title)
        => console.Write(new Rule(title) { Justification = Justify.Left, Style = new Style(Color.Grey) });

    private string StatusMarkup(TargetRunStatus status)
    {
        var (label, color, symbol) = status switch
        {
            TargetRunStatus.Succeeded => ("Succeeded", "green", "✓ "),
            TargetRunStatus.Skipped => ("Skipped", "grey", "– "),
            TargetRunStatus.Failed => ("Failed", "red", "✗ "),
            TargetRunStatus.Canceled => ("Canceled", "yellow", "! "),
            _ => ("Not run", "grey", "· "),
        };
        return $"[{color}]{(console.Profile.Capabilities.Unicode ? symbol : "")}{label}[/]";
    }

    private static string FormatDuration(TimeSpan? duration)
        => duration switch
        {
            null => "-",
            { TotalSeconds: < 1 } elapsed => elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + "ms",
            { TotalMinutes: < 1 } elapsed => elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s",
            { TotalHours: < 1 } elapsed => $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds:00}s",
            { } elapsed => $"{(int)elapsed.TotalHours}h {elapsed.Minutes:00}m {elapsed.Seconds:00}s",
        };
}

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Marmotte.Devops.PowerShell.Generator;
using Spectre.Console;
using Spectre.Console.Cli;

var app = new CommandApp<GenerateCommand>();
app.Configure(config =>
{
    config.SetApplicationName("marmotte-ps");
    config.UseStrictParsing();
});
return app.Run(args);

internal sealed class GenerateSettings : CommandSettings
{
    [CommandOption("--module <NAME>")]
    [Description("Inspect an installed PowerShell module.")]
    public string? Module { get; init; }

    [CommandOption("--input <FILE>")]
    [Description("Read exported metadata without launching PowerShell.")]
    public string? Input { get; init; }

    [CommandOption("--command <NAME>")]
    [Description("Select commands by repeating this option or separating names with commas. Defaults to all supported commands.")]
    public string[] Commands { get; init; } = [];

    [CommandOption("--class <NAME>")]
    [Description("Override the generated C# class name.")]
    public string? ClassName { get; init; }

    [CommandOption("--output <DIR>")]
    [Description("Directory for generated wrappers.")]
    [DefaultValue("Generated")]
    public string Output { get; init; } = "Generated";

    [CommandOption("--shell <EXE>")]
    [Description("PowerShell executable. Defaults to powershell.exe on Windows or pwsh elsewhere.")]
    public string? Shell { get; init; }

    [CommandOption("--save-metadata <FILE>")]
    [Description("Save the inspected signatures for offline use.")]
    public string? Metadata { get; init; }

    [CommandOption("--check")]
    [Description("Fail if the wrapper file is missing or outdated without writing files.")]
    public bool Check { get; init; }

    internal IEnumerable<string> Selected => Commands.SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries));

    public override ValidationResult Validate()
    {
        if ((Module is null) == (Input is null))
            return ValidationResult.Error("Specify one --module or --input.");
        if (Input is not null && (Shell is not null || Metadata is not null))
            return ValidationResult.Error("--shell and --save-metadata require --module.");
        if (Check && Metadata is not null)
            return ValidationResult.Error("--check cannot write metadata.");
        if (Metadata is not null && !Metadata.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return ValidationResult.Error("--save-metadata expects a .json file.");
        if (Module is not null && !Regex.IsMatch(Module, @"\A[A-Za-z][A-Za-z0-9._-]*\z"))
            return ValidationResult.Error($"Invalid module name '{Module}'.");
        foreach (var name in Selected)
            if (!Regex.IsMatch(name, @"\A[A-Za-z][A-Za-z0-9]*-[A-Za-z][A-Za-z0-9]*\z"))
                return ValidationResult.Error($"Invalid command name '{name}'.");
        return ValidationResult.Success();
    }
}

internal sealed class GenerateCommand : Command<GenerateSettings>
{
    public override int Execute(CommandContext context, GenerateSettings settings, CancellationToken cancellationToken)
    {
        var selected = settings.Selected.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var json = settings.Input is not null ? File.ReadAllText(settings.Input) : Inspect(settings.Module!, settings.Shell, selected);
        var (fileName, header, code) = Generator.Generate(json, selected, settings.ClassName);
        var path = Path.GetFullPath(Path.Combine(settings.Output, fileName));
        var existing = File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : null;
        if (settings.Check && existing != code) throw new InvalidOperationException($"Missing or outdated: {path}");
        if (existing is not null && !existing.StartsWith(header, StringComparison.Ordinal))
            throw new InvalidOperationException($"Refusing to overwrite an unrelated file at {path}. Choose a different --class or --output.");

        if (settings.Metadata is not null)
        {
            var target = Path.GetFullPath(settings.Metadata);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, JsonSerializer.Serialize(JsonSerializer.Deserialize<JsonElement>(json),
                new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }
        if (existing != code)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, code);
        }
        Console.WriteLine($"{(existing == code ? "Up to date" : "Generated")} {path}");
        return 0;
    }

    private static string Inspect(string module, string? shell, HashSet<string> selected)
    {
        var temporary = Path.GetTempFileName();
        try
        {
            var start = new ProcessStartInfo(shell ?? (OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh"))
            {
                UseShellExecute = false,
                ArgumentList =
                {
                    "-NoProfile", "-NonInteractive", "-File", Path.Combine(AppContext.BaseDirectory, "Export-Commands.ps1"),
                    "-Module", module, "-OutputPath", temporary
                }
            };
            if (selected.Count > 0)
            {
                start.ArgumentList.Add("-CommandNames");
                start.ArgumentList.Add(string.Join(",", selected));
            }
            using var process = Process.Start(start) ?? throw new InvalidOperationException("PowerShell did not start.");
            process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException($"Could not inspect {module} with {start.FileName}.");
            return File.ReadAllText(temporary);
        }
        finally { File.Delete(temporary); }
    }
}

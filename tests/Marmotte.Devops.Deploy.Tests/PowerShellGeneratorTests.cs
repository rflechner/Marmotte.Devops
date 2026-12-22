using System.Security.Cryptography;
using Marmotte.Deploy.Windows;
using Xunit;
using CmdletGenerator = Marmotte.Devops.PowerShell.Generator.Generator;

namespace Marmotte.Devops.Deploy.Tests;

public sealed class PowerShellGeneratorTests
{
    private sealed record FileRow(string Name, long Length);

    [PowerShellType("System.IO.FileInfo")]
    private sealed record FileEntry(string Name, string FullName, long Length, DateTime LastWriteTimeUtc);

    [PowerShellType("System.IO.DirectoryInfo")]
    private sealed record FolderEntry(string Name, string FullName, DateTime LastWriteTimeUtc);

    private union ChildItem(FolderEntry, FileEntry);
    private union DateResult(DateTime, string);

    [Fact]
    public async Task Each_child_item_keeps_its_remote_type_and_can_be_pattern_matched_in_LINQ()
    {
        using var session = RemoteSession.Local();
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("children-");
        try
        {
            var children = new PowerShellCommand<ChildItem>(@"Microsoft.PowerShell.Management\Get-ChildItem",
                new() { ["LiteralPath"] = directory.FullName });
            Assert.Empty(await session.Run(children, token));
            var folder = directory.CreateSubdirectory("folder");
            var path = Path.Combine(directory.FullName, "one.txt");
            File.WriteAllText(path, "a");

            var rows = await session.Run(children, token);
            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, item => item is FolderEntry entry && entry.FullName == folder.FullName);
            Assert.Contains(rows, item => item is FileEntry { Length: 1 } file && file.FullName == path &&
                file.LastWriteTimeUtc == File.GetLastWriteTimeUtc(path));
            var lengths = from child in children select child is FileEntry file ? file.Length : 0L;
            Assert.Equal(1L, (await session.Run(lengths, token)).Sum());

            var names = new PowerShellCommand<ChildItem>(@"Microsoft.PowerShell.Management\Get-ChildItem",
                new() { ["LiteralPath"] = directory.FullName, ["Name"] = true });
            var error = await Assert.ThrowsAnyAsync<System.Management.Automation.RuntimeException>(() => session.Run(names, token));
            Assert.Contains("System.String", error.Message);
            Assert.Equal(2, (await session.Run(names.AsQuery<string>(), token)).Count);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task Single_scalar_outputs_retain_their_value_and_order()
    {
        using var session = RemoteSession.Local();
        var token = TestContext.Current.CancellationToken;
        var paths = new PowerShellCommand<bool>(@"Microsoft.PowerShell.Management\Test-Path",
            new() { ["LiteralPath"] = new[] { Path.GetTempPath(), Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()) } });
        Assert.Equal([true, false], await session.Run(paths, token));

        var span = new PowerShellCommand<TimeSpan>(@"Microsoft.PowerShell.Utility\New-TimeSpan", new() { ["Seconds"] = 42 });
        Assert.Equal(TimeSpan.FromSeconds(42), Assert.Single(await session.Run(span, token)));
    }

    [Fact]
    public async Task Date_and_ISO_text_use_different_union_cases_even_with_the_same_JSON_representation()
    {
        using var session = RemoteSession.Local();
        var token = TestContext.Current.CancellationToken;
        var when = new DateTime(2026, 1, 15, 12, 30, 45, DateTimeKind.Local);
        PowerShellCommand<DateResult> GetDate(string? format = null) =>
            new(@"Microsoft.PowerShell.Utility\Get-Date", new() { ["Date"] = when, ["Format"] = format });

        var date = Assert.Single(await session.Run(GetDate(), token));
        var text = Assert.Single(await session.Run(GetDate("o"), token));
        Assert.Equal(when, Assert.IsType<DateTime>(date.Value));
        Assert.Equal(when.ToString("o"), Assert.IsType<string>(text.Value));
    }

    [Fact]
    public async Task Query_reads_typed_rows_and_applies_CSharp_filters_and_projections()
    {
        using var session = RemoteSession.Local();
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("query-");
        try
        {
            var files = new PowerShellCommand<FileRow>(@"Microsoft.PowerShell.Management\Get-ChildItem",
                new() { ["LiteralPath"] = directory.FullName });
            var query = from file in files where file.Length > 0 select file.Name;
            Assert.Empty(await session.Run(query, token));
            File.WriteAllText(Path.Combine(directory.FullName, "one.txt"), "a");
            Assert.Equal(["one.txt"], await session.Run(query, token));
            File.WriteAllText(Path.Combine(directory.FullName, "empty.txt"), "");
            Assert.Equal(["one.txt"], await session.Run(query, token));
            var all = from file in files select file;
            Assert.Equal(2, (await session.Run(all, token)).Count);
            Assert.Contains("one.txt", await files.Invoke(session, token));
        }
        finally { directory.Delete(recursive: true); }
    }

    private const string Module = """
        {
          "Module": "Example.Tools",
          "Commands": [
            {"Name":"Get-Entry","Parameters":[
              {"Name":"Force","Type":"SwitchParameter"},
              {"Name":"Path","Type":"String[]","Required":true},
              {"Name":"Mode","Type":"String","Values":["File","Directory"]},
              {"Name":"Event","Type":"Int32"}
            ]},
            {"Name":"Get-Entry","Variant":"LiteralPath","Parameters":[
              {"Name":"LiteralPath","Type":"String[]","Required":true},
              {"Name":"Mode","Type":"String","Values":["File","Directory"]}
            ]},
            {"Name":"Start-Website","Parameters":[{"Name":"Name","Type":"String"}]}
          ]
        }
        """;

    [Fact]
    public void Output_types_generate_shared_records_and_one_stable_union_across_parameter_sets()
    {
        const string metadata = """
            {"Module":"Example.Tools","Commands":[
              {"Name":"Read-Item","Parameters":[],"OutputTypes":["System.IO.FileInfo","System.IO.DirectoryInfo","System.IO.FileInfo"]},
              {"Name":"Read-Item","Variant":"Path","Parameters":[],"OutputTypes":["System.IO.DirectoryInfo","System.IO.FileInfo"]},
              {"Name":"Read-File","Parameters":[],"OutputTypes":["System.IO.FileInfo"]},
              {"Name":"Test-Item","Parameters":[],"OutputTypes":["System.Boolean","System.Boolean"]},
              {"Name":"Read-Unknown","Parameters":[],"OutputTypes":["System.String","External.SomeType"]},
              {"Name":"Read-Other","Parameters":[]}
            ]}
            """;
        var code = CmdletGenerator.Generate(metadata).Code;
        Assert.Single(code.Split('\n'), line => line.Contains("public union ReadItemResult(DirectoryInfo, FileInfo);"));
        Assert.Single(code.Split('\n'), line => line.Contains("public sealed record FileInfo("));
        Assert.Contains("""[PowerShellType("System.IO.DirectoryInfo")]""", code);
        Assert.Contains("PowerShellCommand<ReadItemResult> ReadItem(", code);
        Assert.Contains("PowerShellCommand<ReadItemResult> ReadItemByPath(", code);
        Assert.Contains("PowerShellCommand<FileInfo> ReadFile(", code);
        Assert.Contains("PowerShellCommand<bool> TestItem(", code);
        Assert.Contains("PowerShellCommand ReadUnknown(", code);
        Assert.Contains("PowerShellCommand ReadOther(", code);
        Assert.DoesNotContain("External.SomeType", code);
        Assert.Throws<InvalidDataException>(() => CmdletGenerator.Generate(metadata, className: "ReadItemResult"));
    }

    [Fact]
    public void Older_metadata_preserves_the_existing_service_query()
    {
        var file = CmdletGenerator.Generate("""
            {"Module":"Microsoft.PowerShell.Management","Commands":[{"Name":"Get-Service","Parameters":[]}]}
            """);
        Assert.Contains("PowerShellCommand<ServiceInfo> GetService(", file.Code);
        Assert.Contains("public sealed record ServiceInfo(string Name, string DisplayName, string Status, string StartType);", file.Code);
    }

    [Fact]
    public void Selection_is_case_insensitive_and_keeps_distinct_parameter_sets_and_typed_choices()
    {
        var file = CmdletGenerator.Generate(Module, ["get-entry"]);
        Assert.Equal("Ps.Tools.g.cs", file.FileName);
        Assert.Equal(file, CmdletGenerator.Generate(Module, ["Get-Entry"]));
        Assert.DoesNotContain("StartWebsite", file.Code);
        Assert.Contains("GetEntry(\n            string[] path,\n            bool? force = null", file.Code);
        Assert.Contains("GetEntryByLiteralPath(\n            string[] literalPath", file.Code);
        Assert.Contains("int? @event = null", file.Code);
        Assert.Contains("GetEntryMode? mode = null", file.Code);
        Assert.Contains("""["Mode"] = mode?.ToString()""", file.Code);
        Assert.Single(file.Code.Split('\n'), line => line.Contains("enum GetEntryMode { File, Directory }"));
        Assert.Contains(@"Example.Tools\Get-Entry", file.Code);
    }

    [Fact]
    public void Module_class_can_be_renamed_and_missing_commands_or_unsafe_names_fail_generation()
    {
        var file = CmdletGenerator.Generate(Module, ["Start-Website"], "Iis");
        Assert.Equal("Ps.Iis.g.cs", file.FileName);
        Assert.Contains("public static class Iis", file.Code);
        Assert.Contains("StartWebsite(", file.Code);
        Assert.Throws<InvalidDataException>(() => CmdletGenerator.Generate(Module, ["Unknown-Command"]));
        Assert.Throws<InvalidDataException>(() => CmdletGenerator.Generate(Module, className: "../Unexpected"));
        Assert.Throws<InvalidDataException>(() => CmdletGenerator.Generate(Module.Replace("Get-Entry", "Get-Entry; Bad")));
        Assert.Throws<InvalidDataException>(() => CmdletGenerator.Generate(Module.Replace("LiteralPath", "Invalid-Argument")));
        Assert.Throws<InvalidDataException>(() => CmdletGenerator.Generate(Module.Replace("Int32", "UnknownType")));
    }

    [Fact]
    public async Task Tool_exports_selected_commands_and_detects_drift_offline_without_overwriting_files()
    {
        var root = Directory.CreateTempSubdirectory("marmotte-ps-");
        Task<Shell.ShellExecuteResult> RunAsync(params string[] args) => Shell.Execute("dotnet",
            [typeof(CmdletGenerator).Assembly.Location, .. args], root.FullName, TestContext.Current.CancellationToken);
        try
        {
            var metadata = Path.Combine(root.FullName, "commands.json");
            string[] input = ["--input", "commands.json", "--class", "Selected"];
            if (OperatingSystem.IsWindows())
            {
                var inspected = await RunAsync("--module", "Microsoft.PowerShell.Utility", "--command", "Get-FileHash,Get-Date",
                    "--save-metadata", "commands.json", "--class", "Selected");
                Assert.IsType<Shell.ShellExecuteSuccess>(inspected.Value);
                var json = File.ReadAllText(metadata);
                Assert.Contains("Get-FileHash", json);
                Assert.DoesNotContain("Get-Random", json);
                Assert.Contains("System.DateTime", json);
                var generated = File.ReadAllText(Path.Combine(root.FullName, "Generated", "Ps.Selected.g.cs"));
                Assert.Contains("public union GetDateResult(DateTime, string);", generated);
                Assert.Contains("PowerShellCommand<GetDateResult> GetDate(", generated);
            }
            else
            {
                File.WriteAllText(metadata, Module);
                Assert.IsType<Shell.ShellExecuteSuccess>((await RunAsync(input)).Value);
            }

            var path = Path.Combine(root.FullName, "Generated", "Ps.Selected.g.cs");
            Assert.IsType<Shell.ShellExecuteSuccess>((await RunAsync([.. input, "--check"])).Value);
            File.AppendAllText(path, "// modified");
            Assert.IsType<Shell.ShellExecuteFailure>((await RunAsync([.. input, "--check"])).Value);
            Assert.EndsWith("// modified", File.ReadAllText(path));
            File.WriteAllText(path, "// unrelated");
            Assert.IsType<Shell.ShellExecuteFailure>((await RunAsync(input)).Value);
            Assert.Equal("// unrelated", File.ReadAllText(path));

            var help = Assert.IsType<Shell.ShellExecuteSuccess>((await RunAsync("--help")).Value);
            Assert.Contains("--command", help.StandardOutput);
            Assert.IsType<Shell.ShellExecuteFailure>((await RunAsync([.. input, "--unknown"])).Value);
            Assert.IsType<Shell.ShellExecuteFailure>((await RunAsync([.. input, "--module", "Example.Tools"])).Value);

            File.WriteAllText(metadata, Module);
            var selected = await RunAsync("--input", metadata, "--command", "Get-Entry",
                "--command", "Start-Website,Get-Entry", "--output", "custom");
            Assert.IsType<Shell.ShellExecuteSuccess>(selected.Value);
            var code = File.ReadAllText(Path.Combine(root.FullName, "custom", "Ps.Tools.g.cs"));
            Assert.Contains("GetEntry(", code);
            Assert.Contains("StartWebsite(", code);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task Commands_bind_arrays_and_switches_without_interpreting_text_or_exposing_values_in_the_plan()
    {
        const string literal = "l'été \"$(throw 'unexpected')\"";
        var command = new PowerShellCommand(@"Microsoft.PowerShell.Utility\Write-Output", new()
        {
            ["InputObject"] = new[] { literal, "second" },
            ["NoEnumerate"] = false,
            ["NotAParameter"] = null
        });

        Remote<string> Steps() => command.AsStep();
        Assert.Equal(@"1. Microsoft.PowerShell.Utility\Write-Output", Deploy.ShowPlan(Steps));

        var result = await Deploy.Run(() => Task.FromResult<IRemoteSession>(RemoteSession.Local()), Steps,
            TestContext.Current.CancellationToken);
        Assert.Equal(literal + Environment.NewLine + "second", result);
    }

    [Fact]
    public async Task Commands_select_properties_and_forward_cancellation_and_errors()
    {
        using var session = RemoteSession.Local();
        var token = TestContext.Current.CancellationToken;
        var path = Path.GetTempFileName();
        try
        {
            var command = new PowerShellCommand(@"Microsoft.PowerShell.Utility\Get-FileHash", new()
            {
                ["LiteralPath"] = new[] { path }, ["Algorithm"] = "SHA256"
            }).ExpandProperty("Hash");
            Assert.Equal(Convert.ToHexString(SHA256.HashData(Array.Empty<byte>())), await command.Invoke(session, token));
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => command.Invoke(session, cancellation.Token));
            File.Delete(path);
            await Assert.ThrowsAnyAsync<System.Management.Automation.RuntimeException>(() => command.Invoke(session, token));
        }
        finally { File.Delete(path); }
    }

}

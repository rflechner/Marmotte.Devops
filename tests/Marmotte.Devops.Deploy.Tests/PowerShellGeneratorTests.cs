using System.Security.Cryptography;
using Marmotte.Deploy.Windows;
using Xunit;
using CmdletGenerator = Marmotte.Devops.PowerShell.Generator.Generator;

namespace Marmotte.Devops.Deploy.Tests;

public sealed class PowerShellGeneratorTests
{
    private sealed record FileRow(string Name, long Length);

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
                var inspected = await RunAsync("--module", "Microsoft.PowerShell.Utility", "--command", "Get-FileHash",
                    "--save-metadata", "commands.json", "--class", "Selected");
                Assert.IsType<Shell.ShellExecuteSuccess>(inspected.Value);
                var json = File.ReadAllText(metadata);
                Assert.Contains("Get-FileHash", json);
                Assert.DoesNotContain("Get-Date", json);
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

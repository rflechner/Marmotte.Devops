using System.IO.Compression;
using System.Management.Automation.Runspaces;
using System.Text;
using Marmotte.Deploy.Unix;
using Marmotte.Deploy.Windows;
using Xunit;

namespace Marmotte.Devops.Deploy.Tests;

public sealed class RemoteSessionTests
{
    // Use a local PowerShell runspace to exercise the WinRM implementation without a listener.
    private static RemoteSession LocalSession()
    {
        var runspace = RunspaceFactory.CreateRunspace();
        runspace.Open();
        return new RemoteSession(runspace);
    }

    [Fact]
    public async Task Same_program_accepts_both_sessions_and_awaits_rollback()
    {
        var token = TestContext.Current.CancellationToken;
        var calls = new List<IRemoteSession>();
        Remote<int> Steps() =>
            from first in Remote.Step("Check empty upload", 0, async (session, ct) =>
            {
                calls.Add(session);
                var upload = await session.Upload("missing-" + Guid.NewGuid(), "app", ct);
                Assert.IsType<Shell.ShellExecuteNotStarted>(upload.Value);
                return 1;
            }, async (session, result) =>
            {
                await Task.Yield();
                Assert.Equal(1, result);
                calls.Add(session);
            })
            from second in Remote.Step<int>("Fail", 0, session =>
            {
                calls.Add(session);
                throw new IOException("second");
            })
            select second;

        Assert.Contains("2. Fail", Deploy.ShowPlan(Steps));
        Assert.Empty(calls);
        foreach (IRemoteSession session in new IRemoteSession[] { new SshSession(new(null, "unused.invalid")), LocalSession() })
        {
            await Assert.ThrowsAsync<IOException>(() => Deploy.Run(() => Task.FromResult(session), Steps, token));
            Assert.Equal([session, session, session], calls);
            calls.Clear();
        }
    }

    [Fact]
    public async Task PowerShell_session_handles_commands_errors_and_cancellation()
    {
        using IRemoteSession session = LocalSession();
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(Environment.MachineName, await session.TestConnection(token));
        var error = await session.ExecuteRemoteCommand("throw 'test failure'", token);
        Assert.Contains("test failure", Assert.IsType<Shell.ShellExecuteFailure>(error.Value).ErrorOutput);
        var native = await session.ExecuteRemoteCommand(OperatingSystem.IsWindows() ? "cmd.exe /c exit 7" : "sh -c 'exit 7'", token);
        Assert.Equal(7, Assert.IsType<Shell.ShellExecuteFailure>(native.Value).ExitCode);
        var result = await session.ExecuteRemoteCommand("'ready'", token);
        Assert.Equal("ready", Assert.IsType<Shell.ShellExecuteSuccess>(result.Value).StandardOutput);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var wait = session.ExecuteRemoteCommand("Start-Sleep -Seconds 30", cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }

    [Fact]
    public async Task PowerShell_upload_preserves_tree_binary_chunks_and_empty_files_and_truncates_on_replace()
    {
        using IRemoteSession session = LocalSession();
        var token = TestContext.Current.CancellationToken;
        PathInfo root = Directory.CreateTempSubdirectory("marmotte-remote-").FullName;
        try
        {
            var source = root / "source";
            var target = root / "target ' [1]";
            Directory.CreateDirectory(source / "sub");
            var bytes = new byte[120_000];
            new Random(42).NextBytes(bytes);
            File.WriteAllBytes(source / "sub" / "file name.bin", bytes);
            File.WriteAllBytes(source / "empty.bin", []);
            File.WriteAllText(source / "skip.txt", "skip");
            var result = await session.Upload(source / "**" / "*.bin", target, token);
            Assert.IsType<Shell.ShellExecuteSuccess>(result.Value);
            Assert.Equal(bytes, File.ReadAllBytes(target / "sub" / "file name.bin"));
            Assert.Empty(File.ReadAllBytes(target / "empty.bin"));
            Assert.False(File.Exists(target / "skip.txt"));

            File.WriteAllText(source / "sub" / "file name.bin", "short");
            result = await session.Upload(source, target, token);
            Assert.IsType<Shell.ShellExecuteSuccess>(result.Value);
            Assert.Equal("short", File.ReadAllText(target / "sub" / "file name.bin"));
            Assert.Equal("skip", File.ReadAllText(target / "skip.txt"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Service_deployment_verifies_the_zip_and_rolls_back_invalid_staging_before_touching_services()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Exercises Windows paths in a local runspace.");
        var root = Directory.CreateTempSubdirectory("marmotte-stage-");
        try
        {
            var archive = Path.Combine(root.FullName, "test package.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                zip.CreateEntry("missing-executable.txt");
            var package = new ServicePackage("Worker", Path.Combine(root.FullName, "Worker"), "Worker.exe", archive);
            Remote<string> Steps() => WindowsService.Install(package,
                () => throw new InvalidOperationException("Credentials requested before staging"),
                () => new Dictionary<string, string>());

            var error = await Assert.ThrowsAnyAsync<Exception>(() => Deploy.Run(
                () => Task.FromResult<IRemoteSession>(LocalSession()), Steps, TestContext.Current.CancellationToken));

            Assert.Contains("Missing service executable", error.Message);
            Assert.Equal(archive, Assert.Single(Directory.GetFileSystemEntries(root.FullName)));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task Both_PowerShell_paths_bind_parameters_as_data_and_keep_them_off_the_command_line()
    {
        var token = TestContext.Current.CancellationToken;
        const string script = "param($value) [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($value))";
        const string value = "l'été \"$(throw 'unexpected')\"\n\\end";
        var parameters = new Dictionary<string, string> { ["value"] = value };
        var expected = Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        using IRemoteSession session = LocalSession();
        Assert.Equal(expected, await session.InvokePowerShell(script, parameters, token));

        // Run the exact command SSH would start on the Windows target, with no SSH server.
        var (arguments, input) = SshSession.PowerShellCommand(script, parameters);
        Assert.Equal(arguments, SshSession.PowerShellCommand("throw", null).Arguments);
        if (!OperatingSystem.IsWindows()) return;
        var result = await Shell.ExecuteWithInputAsync(arguments[0], arguments[1..], input, token);
        Assert.Equal(expected, Assert.IsType<Shell.ShellExecuteSuccess>(result.Value).StandardOutput.Trim());
    }
}

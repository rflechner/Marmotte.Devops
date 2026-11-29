using System.Diagnostics;
using System.Text;
using Xunit;
using static Marmotte.Devops.Shell;

namespace Marmotte.Devops.Build.Tests;

public class ShellInteractiveTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public async Task Returns_exit_code_after_delivering_both_output_streams(int exitCode)
    {
        var output = new StringBuilder();

        var result = await RunScriptAsync(
            $"[Console]::Out.Write('standard output'); [Console]::Error.Write('standard error'); exit {exitCode}",
            $"printf 'standard output'; printf 'standard error' >&2; exit {exitCode}",
            text =>
            {
                output.Append(text);
                return new Shell.DoNothingOnExecuteInteractiveOutput();
            }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(exitCode, result);

        Assert.Contains("standard output", output.ToString());
        Assert.Contains("standard error", output.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Responds_to_prompts_without_newlines_and_writes_exact_text(bool useStandardError)
    {
        var output = new StringBuilder();
        var replies = 0;
        var activeCalls = 0;
        var writer = useStandardError ? "Error" : "Out";
        var redirect = useStandardError ? " >&2" : "";

        var result = await RunScriptAsync(
            $$"""
            $reader = [System.IO.StreamReader]::new([Console]::OpenStandardInput())
            [Console]::{{writer}}.Write('First prompt: ')
            [Console]::{{writer}}.Flush()
            $buffer = New-Object char[] 1
            $first = $reader.ReadAsync($buffer, 0, 1)
            if (-not $first.Wait(10000)) { [Environment]::Exit(124) }
            if ($first.Result -ne 1 -or $buffer[0] -ne 'y') { exit 11 }
            [Console]::{{writer}}.Write('Second prompt: ')
            [Console]::{{writer}}.Flush()
            $second = $reader.ReadLineAsync()
            if (-not $second.Wait(10000)) { [Environment]::Exit(124) }
            if ($second.Result -cne 'answer with spaces') { exit 12 }
            [Console]::Out.Write('finished')
            """,
            $$"""
            printf 'First prompt: '{{redirect}}
            IFS= read -r -n 1 -t 10 first || exit 124
            test "$first" = y || exit 11
            printf 'Second prompt: '{{redirect}}
            IFS= read -r -t 10 second || exit 124
            test "$second" = 'answer with spaces' || exit 12
            printf finished
            """,
            text =>
            {
                Assert.Equal(1, Interlocked.Increment(ref activeCalls));
                try
                {
                    output.Append(text);
                    if (replies == 0 && output.ToString().Contains("First prompt: "))
                    {
                        replies++;
                        return new Shell.InputTextOnExecuteInteractiveOutput("y");
                    }

                    if (replies == 1 && output.ToString().Contains("Second prompt: "))
                    {
                        replies++;
                        return new Shell.InputTextOnExecuteInteractiveOutput("answer with spaces\n");
                    }

                    return new Shell.DoNothingOnExecuteInteractiveOutput();
                }
                finally
                {
                    Interlocked.Decrement(ref activeCalls);
                }
            }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(0, result);
        Assert.Equal(2, replies);
        Assert.Contains("finished", output.ToString());
    }

    [Fact]
    public async Task Missing_executable_is_not_started()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ExecuteInteractiveAsync("marmotte-missing-executable", [],
                _ => throw new InvalidOperationException("No output was expected."), null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Missing_working_directory_is_not_started()
    {
        PathInfo directory = Path.Combine(Path.GetTempPath(), "marmotte-missing-" + Guid.NewGuid().ToString("N"));

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => ExecuteInteractiveAsync("dotnet", ["--version"],
            _ => throw new InvalidOperationException("No output was expected."), directory, TestContext.Current.CancellationToken));

        Assert.Contains(directory.Value, exception.Message);
    }

    [Fact]
    public async Task Runs_in_the_given_working_directory()
    {
        PathInfo directory = Path.Combine(Path.GetTempPath(), "marmotte interactive " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(directory / "marker.txt", "");
        try
        {
            var result = await RunScriptAsync(
                "if (-not (Test-Path -LiteralPath 'marker.txt')) { exit 13 }",
                "test -f marker.txt",
                _ => new Shell.DoNothingOnExecuteInteractiveOutput(), directory, TestContext.Current.CancellationToken);

            Assert.Equal(0, result);
        }
        finally
        {
            File.Delete(directory / "marker.txt");
            Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task Callback_exception_is_propagated_and_the_process_is_stopped()
    {
        var expected = new InvalidOperationException("Callback failed.");
        var output = new StringBuilder();
        Process? child = null;
        try
        {
            var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => RunScriptAsync(
                "[Console]::Out.WriteLine($PID); [Console]::Out.Flush(); Start-Sleep -Seconds 10",
                "printf '%s\\n' \"$$\"; sleep 10",
                text =>
                {
                    output.Append(text);
                    if (!output.ToString().Contains('\n'))
                        return new Shell.DoNothingOnExecuteInteractiveOutput();

                    child = Process.GetProcessById(int.Parse(output.ToString().Trim()));
                    throw expected;
                }, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Same(expected, actual);
            Assert.NotNull(child);
            Assert.True(child.HasExited);
        }
        finally
        {
            if (child is not null)
            {
                if (!child.HasExited)
                    child.Kill(entireProcessTree: true);
                child.Dispose();
            }
        }
    }

    [Fact]
    public async Task Cancellation_kills_the_process()
    {
        var output = new StringBuilder();
        Process? child = null;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunScriptAsync(
                "[Console]::Out.WriteLine($PID); [Console]::Out.Flush(); Start-Sleep -Seconds 30",
                "printf '%s\\n' \"$$\"; sleep 30",
                text =>
                {
                    output.Append(text);
                    if (child is null && output.ToString().Contains('\n'))
                    {
                        child = Process.GetProcessById(int.Parse(output.ToString().Trim()));
                        cancellation.Cancel();
                    }

                    return new Shell.DoNothingOnExecuteInteractiveOutput();
                },
                cancellationToken: cancellation.Token));

            Assert.NotNull(child);
            Assert.True(child.HasExited);
        }
        finally
        {
            if (child is not null)
            {
                if (!child.HasExited)
                    child.Kill(entireProcessTree: true);
                child.Dispose();
            }
        }
    }

    private static Task<int> RunScriptAsync(string powershell, string bash,
        Func<string, Shell.ExecuteInteractiveAction> onOutput, PathInfo? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        if (OperatingSystem.IsWindows())
        {
            var script = "$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'; " + powershell;
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return ExecuteInteractiveAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-EncodedCommand", encoded],
                onOutput, workingDirectory, cancellationToken);
        }

        return ExecuteInteractiveAsync("bash", ["-c", bash], onOutput, workingDirectory, cancellationToken);
    }
}

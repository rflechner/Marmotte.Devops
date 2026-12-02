using Xunit;

namespace Marmotte.Devops.Build.Tests;

// Replacing the process-wide console must not overlap other tests.
[Collection<ProcessEnvironmentCollection>]
public class ConsoleStreamingTests
{
    [Fact]
    public async Task Forwarded_stdout_and_stderr_are_visible_while_the_child_is_still_running()
    {
        var directory = Directory.CreateTempSubdirectory("marmotte-streaming-");
        using var output = new BufferedConsoleWriter();
        using var error = new BufferedConsoleWriter();
        var originalOutput = Console.Out;
        var originalError = Console.Error;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        Task<Shell.ShellExecuteResult>? execution = null;
        try
        {
            Console.SetOut(output);
            Console.SetError(error);
            // The child cannot finish until the parent has received both streams, including partial lines.
            execution = OperatingSystem.IsWindows()
                ? Shell.Execute("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", """
                    [Console]::Out.Write('stdout-ready'); [Console]::Out.Flush()
                    [Console]::Error.Write('stderr-ready'); [Console]::Error.Flush()
                    while (-not (Test-Path -LiteralPath 'continue')) { Start-Sleep -Milliseconds 50 }
                    """], directory.FullName, timeout.Token, forwardOutput: true)
                : Shell.Execute("bash", ["-c", """
                    printf stdout-ready
                    printf stderr-ready >&2
                    while ! test -f continue; do sleep 0.05; done
                    """], directory.FullName, timeout.Token, forwardOutput: true);

            while (!output.Output.Contains("stdout-ready") || !error.Output.Contains("stderr-ready"))
            {
                Assert.False(execution.IsCompleted, "The child exited before its output was received.");
                await Task.Delay(10, timeout.Token);
            }
            Assert.False(execution.IsCompleted);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "continue"), "", timeout.Token);

            var result = Assert.IsType<Shell.ShellExecuteSuccess>((await execution).Value);
            Assert.Equal("stdout-ready", result.StandardOutput);
            Assert.Equal("stderr-ready", result.ErrorOutput);
        }
        finally
        {
            try
            {
                await timeout.CancelAsync();
                if (execution is not null)
                {
                    try { await execution; }
                    catch (OperationCanceledException) { }
                }
            }
            finally
            {
                Console.SetOut(originalOutput);
                Console.SetError(originalError);
                directory.Delete(recursive: true);
            }
        }
    }
}

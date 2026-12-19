using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Spectre.Console;

namespace Marmotte.Devops;

/// <summary>
/// Provides methods for executing shell commands.
/// </summary>
public static class Shell
{
    /// <summary>
    /// Represents the result of a shell command that completed successfully.
    /// </summary>
    /// <param name="ExitCode">The exit code returned by the completed process.</param>
    /// <param name="StandardOutput">The standard output.</param>
    /// <param name="ErrorOutput">The error output.</param>
    public record ShellExecuteSuccess(int ExitCode, string StandardOutput, string ErrorOutput);

    /// <summary>
    /// Represents the result of a shell command that completed unsuccessfully.
    /// </summary>
    /// <param name="ExitCode">The non-zero exit code returned by the completed process.</param>
    /// <param name="StandardOutput">The standard output.</param>
    /// <param name="ErrorOutput">The error output.</param>
    public record ShellExecuteFailure(int ExitCode, string StandardOutput, string ErrorOutput);

    /// <summary>
    /// Represents a shell command whose process could not be started,
    /// for example because the executable was not found or is not executable.
    /// </summary>
    /// <param name="Command">The executable name or path that could not be started.</param>
    /// <param name="Reason">The error reported by the operating system.</param>
    public record ShellExecuteNotStarted(string Command, string Reason);

    /// <summary>
    /// Represents the result of a shell command execution: completed successfully,
    /// completed unsuccessfully, or not started at all.
    /// </summary>
    public union ShellExecuteResult(ShellExecuteSuccess, ShellExecuteFailure, ShellExecuteNotStarted);

    public static void ThrowIfNotFailed(this ShellExecuteResult result)
    {
        if (result is ShellExecuteNotStarted notStarted)
        {
            throw new InvalidOperationException($"Could not start shell command: {notStarted.Command} - {notStarted.Reason}.");
        }
        
        if (result is ShellExecuteFailure failure)
        {
            throw new InvalidOperationException($"Shell command failed with exit code {failure.ExitCode}.");
        }
    }
    
    public static async Task ThrowIfNotFailedAsync(this Task<ShellExecuteResult> resultTask)
    {
        var result = await resultTask;
        if (result is ShellExecuteNotStarted notStarted)
        {
            throw new InvalidOperationException($"Could not start shell command: {notStarted.Command} - {notStarted.Reason}.");
        }
        
        if (result is ShellExecuteFailure failure)
        {
            throw new InvalidOperationException($"Shell command failed with exit code {failure.ExitCode}.");
        }
    }
    
    /// <summary>
    /// Executes the specified command with the provided arguments and waits for the process to exit.
    /// </summary>
    /// <param name="command">The executable name or path to run.</param>
    /// <param name="arguments">
    /// The command-line arguments to pass to the executable. Each one reaches the process as a single
    /// argument, even if it contains spaces or quotes.
    /// </param>
    /// <returns>
    /// A result indicating whether the process completed with a zero exit code, completed with a
    /// non-zero exit code, or could not be started.
    /// </returns>
    public static Task<ShellExecuteResult> Execute(string command, params string[] arguments)
        => Execute(command, arguments, workingDirectory: null);

    /// <summary>
    /// Executes the specified command with the provided arguments in the given working directory,
    /// and waits for the process to exit.
    /// </summary>
    /// <param name="command">The executable name or path to run.</param>
    /// <param name="arguments">
    /// The command-line arguments to pass to the executable. Each one reaches the process as a single
    /// argument, even if it contains spaces or quotes.
    /// </param>
    /// <param name="workingDirectory">
    /// The directory to run the process in, or <see langword="null"/> for the current directory.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops waiting for the process. When it is canceled, the process and its child processes are killed
    /// and an <see cref="OperationCanceledException"/> is thrown.
    /// </param>
    /// <param name="forwardOutput">
    /// <see langword="true"/> to also write the standard output and standard error of the process to the
    /// console as they arrive. They are captured in the result either way.
    /// </param>
    /// <returns>
    /// A result indicating whether the process completed with a zero exit code, completed with a
    /// non-zero exit code, or could not be started (including when the working directory does not exist).
    /// </returns>
    public static Task<ShellExecuteResult> Execute(
        string command,
        IReadOnlyCollection<string> arguments,
        PathInfo? workingDirectory = null,
        CancellationToken cancellationToken = default,
        bool forwardOutput = false)
        => ExecuteCoreAsync(command, arguments, workingDirectory, cancellationToken, forwardOutput, null);

    // Stream long-running applications without retaining their entire output. The observer
    // can be called concurrently for stdout and stderr. Arguments may contain environment values.
    internal static Task<ShellExecuteResult> ExecuteObserved(
        string command,
        IReadOnlyCollection<string> arguments,
        Action<string> onOutputLine,
        PathInfo? workingDirectory,
        CancellationToken cancellationToken)
        => ExecuteCoreAsync(command, arguments, workingDirectory, cancellationToken, true, onOutputLine);

    // Capture both streams verbatim while a caller routes live chunks through its own console renderer.
    internal static Task<ShellExecuteResult> ExecuteCaptured(
        string command,
        IReadOnlyCollection<string> arguments,
        Action<string> onOutput,
        Action<string> onError,
        PathInfo? workingDirectory,
        CancellationToken cancellationToken)
        => ExecuteCoreAsync(command, arguments, workingDirectory, cancellationToken, false, null, onOutput, onError);

    // Keep input (including deployment secrets) out of process arguments and console output.
    internal static Task<ShellExecuteResult> ExecuteWithInputAsync(
        string command, IReadOnlyCollection<string> arguments, string input, CancellationToken cancellationToken) =>
        ExecuteCoreAsync(command, arguments, null, cancellationToken, false, null, input: input);

    private static async Task<ShellExecuteResult> ExecuteCoreAsync(
        string command,
        IReadOnlyCollection<string> arguments,
        PathInfo? workingDirectory,
        CancellationToken cancellationToken,
        bool forwardOutput,
        Action<string>? onOutputLine,
        Action<string>? onOutput = null,
        Action<string>? onError = null,
        string? input = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (workingDirectory is not null && !workingDirectory.IsDirectory)
            return new ShellExecuteNotStarted(command, $"Working directory not found: {workingDirectory}");

        using var process = CreateProcess(command, arguments, workingDirectory, redirectStandardInput: input is not null,
            logArguments: onOutputLine is null && input is null);

        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            return new ShellExecuteNotStarted(command, e.Message);
        }

        try
        {
            // Drain both streams concurrently while the process runs. Waiting for exit first, or reading
            // one stream to the end before the other, deadlocks as soon as the process fills a pipe buffer.
            var standardOutputRead = onOutputLine is null
                ? ReadOutputAsync(process.StandardOutput, forwardOutput ? Console.Out : null, cancellationToken, onOutput)
                : ObserveOutputAsync(process.StandardOutput, Console.Out, onOutputLine, cancellationToken);
            var errorOutputRead = onOutputLine is null
                ? ReadOutputAsync(process.StandardError, forwardOutput ? Console.Error : null, cancellationToken, onError)
                : ObserveOutputAsync(process.StandardError, Console.Error, onOutputLine, cancellationToken);

            var exit = process.WaitForExitAsync(cancellationToken);
            // Notice reader failures even when a long-running process has not exited.
            var pending = new List<Task> { exit, standardOutputRead, errorOutputRead };
            if (input is not null)
                pending.Add(WriteInputAsync(process.StandardInput, input, cancellationToken));
            while (pending.Count > 0)
            {
                var completed = await Task.WhenAny(pending);
                pending.Remove(completed);
                await completed;
            }
            var standardOutput = await standardOutputRead;
            var errorOutput = await errorOutputRead;

            return process.ExitCode == 0
                ? new ShellExecuteSuccess(process.ExitCode, standardOutput, errorOutput)
                : new ShellExecuteFailure(process.ExitCode, standardOutput, errorOutput);
        }
        catch
        {
            Stop(process);
            throw;
        }
    }

    private static async Task WriteInputAsync(StreamWriter writer, string input, CancellationToken cancellationToken)
    {
        await writer.WriteLineAsync(input.AsMemory(), cancellationToken);
        writer.Close();
    }

    /// <summary>
    /// Reads a process stream to the end and returns its content, writing each chunk to
    /// <paramref name="forwardTo"/> as it arrives when one is given.
    /// </summary>
    private static async Task<string> ReadOutputAsync(StreamReader reader, TextWriter? forwardTo, CancellationToken cancellationToken,
        Action<string>? observer = null)
    {
        if (forwardTo is null && observer is null)
            return await reader.ReadToEndAsync(cancellationToken);

        var output = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            output.Append(buffer, 0, count);
            if (forwardTo is not null)
            {
                await forwardTo.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                await forwardTo.FlushAsync(cancellationToken);
            }
            observer?.Invoke(new string(buffer, 0, count));
        }

        return output.ToString();
    }

    private static async Task<string> ObserveOutputAsync(
        StreamReader reader, TextWriter writer, Action<string> observer, CancellationToken cancellationToken)
    {
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            observer(line);
            await writer.WriteLineAsync(line.AsMemory(), cancellationToken);
            await writer.FlushAsync(cancellationToken);
        }

        return string.Empty;
    }

    /// <summary>Leaves the process input unchanged after receiving output.</summary>
    public record DoNothingOnExecuteInteractiveOutput;

    /// <summary>Writes the supplied text to the process input and flushes it immediately.</summary>
    /// <param name="Text">The exact text to send, including a newline if the process expects one.</param>
    public record InputTextOnExecuteInteractiveOutput(string Text);

    /// <summary>Describes how to respond to output from an interactive process.</summary>
    public union ExecuteInteractiveAction(DoNothingOnExecuteInteractiveOutput, InputTextOnExecuteInteractiveOutput);

    /// <summary>
    /// Executes a command, forwards its output to the console, and responds through standard input.
    /// </summary>
    /// <param name="command">The executable name or path to run.</param>
    /// <param name="arguments">The command-line arguments, each passed as a single argument.</param>
    /// <param name="onOutput">
    /// Called with chunks from standard output and standard error, including prompts without a newline.
    /// Calls are sequential, never concurrent. A chunk may contain part of a line or multiple lines.
    /// Return <see cref="InputTextOnExecuteInteractiveOutput"/> to send text to standard input.
    /// </param>
    /// <param name="workingDirectory">
    /// The directory to run the process in, or <see langword="null"/> for the current directory.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops waiting for the process. When it is canceled, the process and its child processes are killed
    /// and an <see cref="OperationCanceledException"/> is thrown.
    /// </param>
    /// <returns>The exit code of the process.</returns>
    /// <exception cref="ArgumentException">The working directory does not exist.</exception>
    /// <exception cref="InvalidOperationException">The process could not be started.</exception>
    /// <remarks>If output handling throws, the process is terminated and the exception is propagated.</remarks>
    public static async Task<int> ExecuteInteractive(
        string command,
        IReadOnlyCollection<string> arguments,
        Func<string, ExecuteInteractiveAction> onOutput,
        PathInfo? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onOutput);
        cancellationToken.ThrowIfCancellationRequested();

        if (workingDirectory is not null && !workingDirectory.IsDirectory)
            throw new ArgumentException($"Working directory not found: {workingDirectory}", nameof(workingDirectory));

        using var process = CreateProcess(command, arguments, workingDirectory, redirectStandardInput: true);

        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            throw new InvalidOperationException("Failed to start process", e);
        }

        try
        {
            var pending = new List<(StreamReader Reader, TextWriter Writer, char[] Buffer, Task<int> Read)>();
            QueueRead(process.StandardOutput, Console.Out, new char[4096]);
            QueueRead(process.StandardError, Console.Error, new char[4096]);

            while (pending.Count > 0)
            {
                var completed = await Task.WhenAny(pending.Select(stream => stream.Read));
                var index = pending.FindIndex(stream => stream.Read == completed);
                var (reader, writer, buffer, _) = pending[index];
                pending.RemoveAt(index);

                var count = await completed;
                if (count == 0)
                    continue;

                var output = new string(buffer, 0, count);
                await writer.WriteAsync(output, cancellationToken);
                await writer.FlushAsync(cancellationToken);

                if (onOutput(output) is InputTextOnExecuteInteractiveOutput input)
                {
                    await process.StandardInput.WriteAsync(input.Text.AsMemory(), cancellationToken);
                    await process.StandardInput.FlushAsync(cancellationToken);
                }

                QueueRead(reader, writer, buffer);
            }

            await process.WaitForExitAsync(cancellationToken);

            void QueueRead(StreamReader reader, TextWriter writer, char[] buffer)
                => pending.Add((reader, writer, buffer, reader.ReadAsync(buffer.AsMemory(), cancellationToken).AsTask()));
        }
        catch
        {
            Stop(process);
            throw;
        }

        return process.ExitCode;
    }

    private static Process CreateProcess(
        string command,
        IReadOnlyCollection<string> arguments,
        PathInfo? workingDirectory,
        bool redirectStandardInput,
        bool logArguments = true)
    {
        var process = new Process();
        process.StartInfo.FileName = command;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.RedirectStandardInput = redirectStandardInput;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;

        if (workingDirectory is not null)
            process.StartInfo.WorkingDirectory = workingDirectory;

        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        var displayArguments = logArguments ? string.Join(' ', arguments) : "(arguments omitted)";
        AnsiConsole.MarkupLine($"[gray]running [/][white]{Markup.Escape(command)} {Markup.Escape(displayArguments)}[/]");
        AnsiConsole.Console.Profile.Out.Writer.Flush();
        return process;
    }

    /// <summary>Kills a started process and its child processes, then waits for it to exit.</summary>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // The process exited between the check and the kill.
        }

        process.WaitForExit();
    }
}

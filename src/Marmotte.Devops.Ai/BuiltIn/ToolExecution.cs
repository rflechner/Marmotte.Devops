namespace Marmotte.Devops.Ai;

internal sealed record CommandResult(bool Succeeded, bool Started, int? ExitCode, string StandardOutput,
    string ErrorOutput, bool OutputTruncated, bool TimedOut = false, string? StartError = null);

internal sealed class ToolExecution
{
    private readonly TimeSpan _timeout;
    private readonly int _maxOutputCharacters;
    private string? _failure;

    internal ToolExecution(PathInfo workingDirectory, TimeSpan? timeout, int maxOutputCharacters)
    {
        WorkingDirectory = ResolveDirectory(workingDirectory);
        _timeout = timeout ?? TimeSpan.FromMinutes(2);
        if (_timeout <= TimeSpan.Zero || _timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Supply a positive, finite command timeout.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputCharacters);
        _maxOutputCharacters = maxOutputCharacters;
    }

    internal PathInfo WorkingDirectory { get; }
    internal string? Failure => Volatile.Read(ref _failure);

    internal async Task<CommandResult> RunAsync(string operation, Func<CancellationToken, Task<Shell.ShellExecuteResult>> execute,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        CommandResult result;
        try
        {
            result = (await execute(deadline.Token).ConfigureAwait(false)).Value switch
            {
                Shell.ShellExecuteSuccess success => FromOutput(true, success.ExitCode, success.StandardOutput, success.ErrorOutput),
                Shell.ShellExecuteFailure failure => FromOutput(false, failure.ExitCode, failure.StandardOutput, failure.ErrorOutput),
                Shell.ShellExecuteNotStarted notStarted => new(false, false, null, "", "", false, StartError: notStarted.Reason),
                _ => throw new InvalidOperationException("Unknown process result."),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            result = new(false, true, null, "", "", false, TimedOut: true);
        }
        catch
        {
            RecordFailure($"{operation} was interrupted");
            throw;
        }
        if (!result.Succeeded)
            RecordFailure($"{operation}: {(result.TimedOut ? "timed out" : result.Started ? $"exit code {result.ExitCode}" : "could not start")}");
        return result;
    }

    private void RecordFailure(string failure) => Interlocked.CompareExchange(ref _failure, failure, null);

    private CommandResult FromOutput(bool succeeded, int exitCode, string output, string error)
        => new(succeeded, true, exitCode, Tail(output, _maxOutputCharacters), Tail(error, _maxOutputCharacters),
            output.Length > _maxOutputCharacters || error.Length > _maxOutputCharacters);

    internal static string Tail(string value, int limit) => value.Length > limit ? value[^limit..] : value;

    internal static PathInfo ResolveDirectory(PathInfo directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory.Value);
        var path = Path.GetFullPath(directory.Value);
        if (!Directory.Exists(path))
            throw new ArgumentException($"Directory not found: {path}", nameof(directory));
        return path;
    }
}

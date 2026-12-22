namespace Marmotte.Devops.Deploy;

/// <summary>A command with a default result type for LINQ queries.</summary>
public sealed class PowerShellCommand<T>(string name, Dictionary<string, object?> parameters)
    : PowerShellCommand(name, parameters)
{
    public PowerShellQuery<T> Where(Func<T, bool> predicate) => AsQuery<T>().Where(predicate);
    public PowerShellQuery<TResult> Select<TResult>(Func<T, TResult> selector) => AsQuery<T>().Select(selector);
}

/// <summary>Deferred PowerShell results. Predicates and projections run locally.</summary>
public sealed class PowerShellQuery<T>
{
    internal PowerShellQuery(Func<IRemoteSession, CancellationToken, Task<IEnumerable<T>>> read) => ReadAsync = read;
    internal Func<IRemoteSession, CancellationToken, Task<IEnumerable<T>>> ReadAsync { get; }

    public PowerShellQuery<T> Where(Func<T, bool> predicate) =>
        new(async (session, token) => (await ReadAsync(session, token)).Where(predicate));

    public PowerShellQuery<TResult> Select<TResult>(Func<T, TResult> selector) =>
        new(async (session, token) => (await ReadAsync(session, token)).Select(selector));
}

public static class PowerShellQueryExtensions
{
    /// <summary>Runs a typed command and returns one value per PowerShell output object.</summary>
    public static Task<IReadOnlyList<T>> Run<T>(this IRemoteSession session, PowerShellCommand<T> command,
        CancellationToken cancellationToken = default) =>
        session.Run(command.AsQuery<T>(), cancellationToken);

    /// <summary>Runs the command once and materializes the LINQ result.</summary>
    public static async Task<IReadOnlyList<T>> Run<T>(this IRemoteSession session, PowerShellQuery<T> query,
        CancellationToken cancellationToken = default) =>
        (await query.ReadAsync(session, cancellationToken)).ToArray();
}

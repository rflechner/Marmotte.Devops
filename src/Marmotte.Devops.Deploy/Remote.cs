namespace Marmotte.Devops.Deploy;

/// <summary>Deferred computation. All steps in one run share a session and rollback stack.</summary>
public sealed class Remote<T>
{
    internal Remote(Func<Deployment, Task<T>> run) => RunAsync = run;
    internal Func<Deployment, Task<T>> RunAsync { get; }

    public Remote<TResult> Select<TResult>(Func<T, TResult> map) =>
        new(async context => map(await RunAsync(context)));

    public Remote<TResult> SelectMany<TResult>(Func<T, Remote<TResult>> bind) =>
        new(async context => await bind(await RunAsync(context)).RunAsync(context));

    public Remote<TResult> SelectMany<TNext, TResult>(
        Func<T, Remote<TNext>> bind, Func<T, TNext, TResult> project) =>
        SelectMany(value => bind(value).Select(next => project(value, next)));
}

public static class Remote
{
    public static Remote<T> Return<T>(T value) => new(_ => Task.FromResult(value));

    /// <summary>Use a representative preview value. Only the execution delegate may perform I/O.</summary>
    public static Remote<T> Step<T>(string description, T preview,
        Func<IRemoteSession, T> execute, Action<IRemoteSession, T>? undo = null) =>
        Step(description, preview, (session, _) => Task.FromResult(execute(session)),
            undo is null ? null : (session, value) =>
            {
                undo(session, value);
                return Task.CompletedTask;
            });

    /// <summary>Awaits execution before the next step. Rollback runs even after cancellation.</summary>
    public static Remote<T> Step<T>(string description, T preview,
        Func<IRemoteSession, CancellationToken, Task<T>> execute, Func<IRemoteSession, T, Task>? undo = null) =>
        new(async context =>
        {
            if (context.Plan is { } plan)
            {
                plan.Add(description);
                return preview;
            }

            context.CancellationToken.ThrowIfCancellationRequested();
            var session = context.Session!;
            var result = await execute(session, context.CancellationToken);
            if (undo != null) context.Rollback.Push(() => undo(session, result));
            return result;
        });
}

internal sealed class Deployment(IRemoteSession? session, List<string>? plan, CancellationToken cancellationToken = default)
{
    internal IRemoteSession? Session { get; } = session;
    internal List<string>? Plan { get; } = plan;
    internal CancellationToken CancellationToken { get; } = cancellationToken;
    internal Stack<Func<Task>> Rollback { get; } = new();
    internal Stack<Func<Task>> Cleanup { get; } = new();
}

public static class Deploy
{
    /// <summary>Previews the program without opening a session or running execution delegates.</summary>
    public static string ShowPlan<T>(Func<Remote<T>> build)
    {
        var steps = new List<string>();
        build().RunAsync(new Deployment(null, steps)).GetAwaiter().GetResult();
        return string.Join(Environment.NewLine, steps.Select((step, i) => $"{i + 1}. {step}"));
    }

    /// <summary>Runs a deployment with a synchronous connection factory.</summary>
    public static T Run<T>(Func<IRemoteSession> connect, Func<Remote<T>> build) =>
        Task.Run(() => Run(() => Task.FromResult(connect()), build)).GetAwaiter().GetResult();

    /// <summary>Opens one session and disposes it after all steps, rollback and cleanup have finished.</summary>
    public static async Task<T> Run<T>(Func<Task<IRemoteSession>> connect, Func<Remote<T>> build,
        CancellationToken cancellationToken = default)
    {
        var program = build();
        cancellationToken.ThrowIfCancellationRequested();
        using var session = await connect();
        var context = new Deployment(session, null, cancellationToken);
        T result;
        try { result = await program.RunAsync(context); }
        catch (Exception original)
        {
            List<Exception> errors = [original];
            while (context.Rollback.TryPop(out var undo))
            {
                try { await undo(); }
                catch (Exception error) { errors.Add(error); }
            }
            if (errors.Count > 1) throw new AggregateException("Deployment and rollback failed.", errors);
            throw;
        }
        while (context.Cleanup.TryPop(out var cleanup)) await cleanup();
        return result;
    }
}

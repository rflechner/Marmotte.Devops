using System.Runtime.Versioning;

namespace Marmotte.Deploy.Windows;

/// <summary>Deferred computation. All steps in one run share a session and rollback stack.</summary>
public sealed class Remote<T>
{
    internal Remote(Func<Deployment, T> run) => Run = run;
    internal Func<Deployment, T> Run { get; }

    public Remote<TResult> Select<TResult>(Func<T, TResult> map) =>
        new(context => map(Run(context)));

    public Remote<TResult> SelectMany<TResult>(Func<T, Remote<TResult>> bind) =>
        new(context => bind(Run(context)).Run(context));

    public Remote<TResult> SelectMany<TNext, TResult>(
        Func<T, Remote<TNext>> bind, Func<T, TNext, TResult> project) =>
        SelectMany(value => bind(value).Select(next => project(value, next)));
}

public static class Remote
{
    public static Remote<T> Return<T>(T value) => new(_ => value);

    /// <summary>Use a representative preview value. Only the execution delegate may perform I/O.</summary>
    public static Remote<T> Step<T>(string description, T preview,
        Func<RemoteSession, T> execute, Action<RemoteSession, T>? undo = null) =>
        new(context =>
        {
            if (context.Plan is { } plan)
            {
                plan.Add(description);
                return preview;
            }

            var session = context.Session!;
            var result = execute(session);
            if (undo != null) context.Rollback.Push(() => undo(session, result));
            return result;
        });
}

internal sealed class Deployment(RemoteSession? session, List<string>? plan)
{
    internal RemoteSession? Session { get; } = session;
    internal List<string>? Plan { get; } = plan;
    internal Stack<Action> Rollback { get; } = new();
    internal Stack<Action> Cleanup { get; } = new();
}

public static class Deploy
{
    public static string ShowPlan<T>(Func<Remote<T>> build)
    {
        var steps = new List<string>();
        build().Run(new Deployment(null, steps));
        return string.Join(Environment.NewLine, steps.Select((step, i) => $"{i + 1}. {step}"));
    }

    [SupportedOSPlatform("windows")]
    public static T Run<T>(Func<RemoteSession> connect, Func<Remote<T>> build)
    {
        var program = build();
        using var session = connect();
        return Execute(program, new Deployment(session, null));
    }

    internal static T Execute<T>(Remote<T> program, Deployment context)
    {
        T result;
        try { result = program.Run(context); }
        catch (Exception original)
        {
            List<Exception> errors = [original];
            while (context.Rollback.TryPop(out var undo))
            {
                try { undo(); }
                catch (Exception error) { errors.Add(error); }
            }
            if (errors.Count > 1) throw new AggregateException("Deployment and rollback failed.", errors);
            throw;
        }
        while (context.Cleanup.TryPop(out var cleanup)) cleanup();
        return result;
    }
}

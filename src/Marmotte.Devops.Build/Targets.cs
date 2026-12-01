using System.Diagnostics;
using Spectre.Console;
using static Marmotte.Devops.Shell;

namespace Marmotte.Devops.Build;

/// <summary>
/// A minimal target DSL: declare named targets with the names of the targets they depend on,
/// then run one of them with <see cref="RunTarget(string[], string, CancellationToken)"/>.
/// </summary>
/// <remarks>
/// <para>
/// Target names are compared case-insensitively. Targets can be declared in any order: dependencies are resolved
/// and checked when a target runs.
/// </para>
/// <para>
/// A target action can be synchronous or asynchronous, and can take the <see cref="CancellationToken"/> passed to
/// <see cref="RunTarget(string[], string, CancellationToken)"/> to forward it to the commands it runs.
/// An action that returns a <see cref="Shell.ShellExecuteResult"/> fails the build when the command failed or
/// did not start.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// using static Marmotte.Devops.Build.Targets;
///
/// Target("Clean", () => Dotnet.Clean());
/// Target("Build", ["Clean"], cancellationToken => Dotnet.Build(cancellationToken: cancellationToken));
/// Target("Deploy", ["Build"], () => Console.WriteLine("Deploying"), when: () => args.Contains("--deploy"));
///
/// return await RunTarget(args, defaultTarget: "Deploy");
/// </code>
/// <para>
/// Run the script with <c>--target Build --no-deps</c> to run <c>Build</c> alone, without <c>Clean</c>, while
/// debugging it.
/// </para>
/// </example>
public static class Targets
{
    private sealed record Definition(string Name, string[] DependsOn, Func<CancellationToken, Task>? Action, Func<bool>? When);

    private const string NoDependenciesOption = "--no-deps";

    private static readonly List<Definition> Declared = [];

    /// <summary>Declares a target without dependencies.</summary>
    /// <param name="name">A unique name, compared case-insensitively.</param>
    /// <param name="action">The work to do. Throw an exception to fail the build.</param>
    /// <param name="when">
    /// An optional condition evaluated right before the target would run, after its dependencies.
    /// When it returns <see langword="false"/>, the target is skipped; its dependencies still run.
    /// </param>
    public static void Target(string name, Action action, Func<bool>? when = null)
        => Target(name, [], action, when);

    /// <inheritdoc cref="Target(string, Action, Func{bool})"/>
    public static void Target(string name, Func<Task> action, Func<bool>? when = null)
        => Target(name, [], action, when);

    /// <inheritdoc cref="Target(string, Action, Func{bool})"/>
    /// <param name="action">
    /// The work to do, which receives the build cancellation token. Throw an exception to fail the build.
    /// </param>
    public static void Target(string name, Func<CancellationToken, Task> action, Func<bool>? when = null)
        => Target(name, [], action, when);

    /// <summary>Declares a target without dependencies that runs a shell command.</summary>
    /// <param name="name">A unique name, compared case-insensitively.</param>
    /// <param name="action">The command to run. A failed or unstarted command fails the build.</param>
    /// <param name="when">
    /// An optional condition evaluated right before the target would run, after its dependencies.
    /// When it returns <see langword="false"/>, the target is skipped; its dependencies still run.
    /// </param>
    public static void Target(string name, Func<Shell.ShellExecuteResult> action, Func<bool>? when = null)
        => Target(name, [], action, when);

    /// <inheritdoc cref="Target(string, Func{Shell.ShellExecuteResult}, Func{bool})"/>
    public static void Target(string name, Func<Task<Shell.ShellExecuteResult>> action, Func<bool>? when = null)
        => Target(name, [], action, when);

    /// <inheritdoc cref="Target(string, Func{Shell.ShellExecuteResult}, Func{bool})"/>
    /// <param name="action">
    /// The command to run, which receives the build cancellation token. A failed or unstarted command fails the build.
    /// </param>
    public static void Target(string name, Func<CancellationToken, Task<Shell.ShellExecuteResult>> action, Func<bool>? when = null)
        => Target(name, [], action, when);

    /// <summary>Declares a target that runs after its dependencies, or only groups them when no action is given.</summary>
    /// <param name="name">A unique name, compared case-insensitively.</param>
    /// <param name="dependsOn">Names of the targets to run first, in this order. Each target runs at most once per build.</param>
    /// <param name="action">The work to do, or <see langword="null"/>. Throw an exception to fail the build.</param>
    /// <param name="when">
    /// An optional condition evaluated right before the target would run, after its dependencies.
    /// When it returns <see langword="false"/>, the target is skipped; its dependencies still run.
    /// </param>
    public static void Target(string name, IReadOnlyList<string> dependsOn, Action? action = null, Func<bool>? when = null)
        => Declare(name, dependsOn, action is null ? null : _ =>
        {
            action();
            return Task.CompletedTask;
        }, when);

    /// <summary>Declares a target that runs after its dependencies.</summary>
    /// <param name="name">A unique name, compared case-insensitively.</param>
    /// <param name="dependsOn">Names of the targets to run first, in this order. Each target runs at most once per build.</param>
    /// <param name="action">The work to do. Throw an exception to fail the build.</param>
    /// <param name="when">
    /// An optional condition evaluated right before the target would run, after its dependencies.
    /// When it returns <see langword="false"/>, the target is skipped; its dependencies still run.
    /// </param>
    public static void Target(string name, IReadOnlyList<string> dependsOn, Func<Task> action, Func<bool>? when = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        Declare(name, dependsOn, _ => action(), when);
    }

    /// <inheritdoc cref="Target(string, IReadOnlyList{string}, Func{Task}, Func{bool})"/>
    /// <param name="action">
    /// The work to do, which receives the build cancellation token. Throw an exception to fail the build.
    /// </param>
    public static void Target(string name, IReadOnlyList<string> dependsOn, Func<CancellationToken, Task> action, Func<bool>? when = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        Declare(name, dependsOn, action, when);
    }

    /// <summary>Declares a target that runs a shell command after its dependencies.</summary>
    /// <param name="name">A unique name, compared case-insensitively.</param>
    /// <param name="dependsOn">Names of the targets to run first, in this order. Each target runs at most once per build.</param>
    /// <param name="action">The command to run. A failed or unstarted command fails the build.</param>
    /// <param name="when">
    /// An optional condition evaluated right before the target would run, after its dependencies.
    /// When it returns <see langword="false"/>, the target is skipped; its dependencies still run.
    /// </param>
    public static void Target(string name, IReadOnlyList<string> dependsOn, Func<Shell.ShellExecuteResult> action, Func<bool>? when = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        Declare(name, dependsOn, _ =>
        {
            action().ThrowIfNotFailed();
            return Task.CompletedTask;
        }, when);
    }

    /// <inheritdoc cref="Target(string, IReadOnlyList{string}, Func{Shell.ShellExecuteResult}, Func{bool})"/>
    public static void Target(string name, IReadOnlyList<string> dependsOn, Func<Task<Shell.ShellExecuteResult>> action, Func<bool>? when = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        Declare(name, dependsOn, async _ => (await action()).ThrowIfNotFailed(), when);
    }

    /// <inheritdoc cref="Target(string, IReadOnlyList{string}, Func{Shell.ShellExecuteResult}, Func{bool})"/>
    /// <param name="name">Name of the target.</param>
    /// <param name="dependsOn">Targets this target depends on.</param>
    /// <param name="action">
    /// The command to run, which receives the build cancellation token. A failed or unstarted command fails the build.
    /// </param>
    /// <param name="when">Condition to run the target.</param>
    public static void Target(string name, IReadOnlyList<string> dependsOn, Func<CancellationToken, Task<Shell.ShellExecuteResult>> action, Func<bool>? when = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        Declare(name, dependsOn, async cancellationToken => (await action(cancellationToken)).ThrowIfNotFailed(), when);
    }

    /// <summary>
    /// Runs the target named by <c>--target &lt;name&gt;</c> in <paramref name="args"/>, or <paramref name="defaultTarget"/>
    /// when the option is absent, after its dependencies. See <see cref="RunTarget(string, CancellationToken)"/>.
    /// With <c>--plan</c>, only checks the targets and prints the dependency tree and execution order, without running anything.
    /// With <c>--no-deps</c>, runs the target alone, without its dependencies, to debug it quickly once they have run.
    /// </summary>
    /// <param name="args">
    /// The script arguments. Arguments other than <c>--target</c>, <c>--plan</c> and <c>--no-deps</c> are ignored.
    /// </param>
    /// <param name="defaultTarget">The name of the target to run when <c>--target</c> is not given.</param>
    /// <param name="cancellationToken">
    /// Passed to the target actions that take one. When it is canceled, the running target is stopped and the
    /// remaining targets are not run.
    /// </param>
    /// <returns>0 when every target succeeded or was skipped, or when the plan is valid; otherwise 1.</returns>
    /// <remarks>
    /// While the targets run, the first Ctrl+C (or <c>SIGTERM</c>) cancels the build like
    /// <paramref name="cancellationToken"/>: commands started with the token are killed and the remaining targets
    /// are skipped. A second Ctrl+C terminates the script at once.
    /// </remarks>
    public static async Task<int> RunTarget(string[] args, string defaultTarget, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultTarget);

        var name = defaultTarget;
        var index = Array.IndexOf(args, "--target");
        if (index >= 0)
        {
            if (index + 1 >= args.Length || args[index + 1].StartsWith('-'))
            {
                AnsiConsole.MarkupLine("[red]--target requires a target name.[/]");
                return 1;
            }

            name = args[index + 1];
        }

        var skipDependencies = args.Contains(NoDependenciesOption);
        if (args.Contains("--plan"))
            return ShowPlan(name, skipDependencies);

        using var interrupt = new InterruptCancellation(cancellationToken);
        return await RunTarget(name, skipDependencies, interrupt.Token);
    }

    /// <summary>
    /// Checks every declared target, then runs the named target after its dependencies, depth first,
    /// each target at most once. The first exception stops the build.
    /// </summary>
    /// <remarks>
    /// Nothing runs when a name is declared twice, a dependency is not declared, dependencies form a cycle,
    /// or <paramref name="name"/> is unknown.
    /// </remarks>
    /// <param name="name">The name of the target to run, compared case-insensitively.</param>
    /// <param name="cancellationToken">
    /// Passed to the target actions that take one. When it is canceled, the running target is stopped and the
    /// remaining targets are not run.
    /// </param>
    /// <returns>0 when every target succeeded or was skipped, otherwise 1.</returns>
    public static Task<int> RunTarget(string name, CancellationToken cancellationToken = default)
        => RunTarget(name, skipDependencies: false, cancellationToken);

    /// <summary>
    /// Checks every declared target, then runs the named target, after its dependencies unless
    /// <paramref name="skipDependencies"/> is <see langword="true"/>. See <see cref="RunTarget(string, CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// Skipping the dependencies speeds up debugging a target once its dependencies have run, for example to run the
    /// tests again without cleaning and building. The target's own <c>when</c> condition is still evaluated, and every
    /// declared target is still checked.
    /// </remarks>
    /// <param name="name">The name of the target to run, compared case-insensitively.</param>
    /// <param name="skipDependencies">
    /// <see langword="true"/> to run the target alone, without its dependencies; <see langword="false"/> to run them first.
    /// </param>
    /// <param name="cancellationToken">
    /// Passed to the target actions that take one. When it is canceled, the running target is stopped and the
    /// remaining targets are not run.
    /// </param>
    /// <returns>0 when every target succeeded or was skipped, otherwise 1.</returns>
    public static Task<int> RunTarget(string name, bool skipDependencies, CancellationToken cancellationToken = default)
        => RunTargetAsync(name, skipDependencies, cancellationToken, AnsiConsole.Console);

    internal static async Task<int> RunTargetAsync(
        string name, bool skipDependencies, CancellationToken cancellationToken, IAnsiConsole console)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (Resolve(name, console) is not { } resolved)
            return 1;

        var (plan, skipped) = GetExecutionOrder(resolved.Target, resolved.Targets, skipDependencies);
        var display = new TargetRunDisplay(console, plan.Select(target => target.Name).ToArray());
        display.ShowPlan(skipped.Select(target => target.Name).ToArray());

        var stopwatch = Stopwatch.StartNew();
        var outcome = TargetRunStatus.Succeeded;
        for (var index = 0; index < plan.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                outcome = TargetRunStatus.Canceled;
                break;
            }

            var current = plan[index];
            display.Start(index);
            var targetStopwatch = Stopwatch.StartNew();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (current.When?.Invoke() == false)
                {
                    display.Complete(index, TargetRunStatus.Skipped);
                    continue;
                }

                if (current.Action is not null)
                    await current.Action(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                display.Complete(index, TargetRunStatus.Succeeded, targetStopwatch.Elapsed);
            }
            // Ctrl+C also reaches the child processes, which may exit with a failure before the cancellation is
            // observed: any error after a cancellation request is reported as the cancellation.
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                outcome = TargetRunStatus.Canceled;
                display.Complete(index, outcome, targetStopwatch.Elapsed);
                break;
            }
            catch (Exception e)
            {
                outcome = TargetRunStatus.Failed;
                display.Complete(index, outcome, targetStopwatch.Elapsed);
                console.WriteException(e, ExceptionFormats.ShortenEverything);
                break;
            }
        }

        stopwatch.Stop();
        display.Summary(outcome, stopwatch.Elapsed);
        return outcome == TargetRunStatus.Succeeded ? 0 : 1;
    }

    private static void Declare(string name, IReadOnlyList<string> dependsOn, Func<CancellationToken, Task>? action, Func<bool>? when)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(dependsOn);
        if (dependsOn.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Dependency names cannot be empty.", nameof(dependsOn));

        Declared.Add(new Definition(name, [.. dependsOn], action, when));
    }

    /// <summary>Forgets every declared target. Lets tests start from an empty set of targets.</summary>
    internal static void Clear() => Declared.Clear();

    /// <summary>Checks the targets, then prints the dependency tree of the named target and its execution order.</summary>
    private static int ShowPlan(string name, bool skipDependencies)
    {
        if (Resolve(name) is not { } resolved)
            return 1;

        var (target, targets) = resolved;
        var tree = new Tree(Label(target));
        AddDependencies(tree, target);
        AnsiConsole.Write(tree);

        var (plan, skipped) = GetExecutionOrder(target, targets, skipDependencies);
        AnsiConsole.MarkupLine($"[gray]Execution order: {Names(plan)}[/]");
        if (skipped.Count > 0)
            AnsiConsole.MarkupLine($"[gray]Skipped with {NoDependenciesOption}: {Names(skipped)}[/]");
        return 0;

        void AddDependencies(IHasTreeNodes parent, Definition current)
        {
            foreach (var dependency in current.DependsOn)
            {
                var next = targets[dependency];
                AddDependencies(parent.AddNode(Label(next)), next);
            }
        }

        static string Label(Definition target)
            => Markup.Escape(target.Name) + (target.When is null ? "" : " [gray](conditional)[/]");
    }

    /// <summary>Checks every declared target and finds the named one, printing the errors when there are any.</summary>
    private static (Definition Target, Dictionary<string, Definition> Targets)? Resolve(string name, IAnsiConsole? console = null)
    {
        console ??= AnsiConsole.Console;
        var errors = new List<string>();
        var targets = Check(errors);
        if (errors.Count > 0)
        {
            console.MarkupLine("[red]Invalid targets:[/]");
            foreach (var error in errors)
                console.MarkupLine($"[red]  - {Markup.Escape(error)}[/]");
            return null;
        }

        if (!targets.TryGetValue(name, out var target))
        {
            var available = string.Join(", ", targets.Keys);
            console.MarkupLine($"[red]Unknown target {Markup.Escape(name)}. Available targets: {Markup.Escape(available)}.[/]");
            return null;
        }

        return (target, targets);
    }

    /// <summary>
    /// Lists the targets to run, dependencies first, and the dependencies left out when
    /// <paramref name="skipDependencies"/> is <see langword="true"/>.
    /// </summary>
    private static (List<Definition> Run, List<Definition> Skipped) GetExecutionOrder(
        Definition target, Dictionary<string, Definition> targets, bool skipDependencies)
    {
        var plan = new List<Definition>();
        AddWithDependencies(target, targets, plan);
        if (!skipDependencies)
            return (plan, []);

        // The target always comes last: everything before it is a dependency.
        return ([target], plan[..^1]);
    }

    private static string Names(IEnumerable<Definition> targets)
        => Markup.Escape(string.Join(", ", targets.Select(target => target.Name)));

    /// <summary>Indexes the declared targets by name and adds an error for each duplicate, unknown dependency and cycle.</summary>
    private static Dictionary<string, Definition> Check(List<string> errors)
    {
        var targets = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in Declared)
        {
            if (!targets.TryAdd(target.Name, target))
                errors.Add($"Target {target.Name} is declared more than once.");
        }

        foreach (var target in targets.Values)
        foreach (var dependency in target.DependsOn.Where(dependency => !targets.ContainsKey(dependency)))
            errors.Add($"Target {target.Name} depends on unknown target {dependency}.");

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = new List<string>();
        foreach (var target in targets.Values)
            FindCycles(target);

        return targets;

        void FindCycles(Definition target)
        {
            var start = path.FindIndex(name => string.Equals(name, target.Name, StringComparison.OrdinalIgnoreCase));
            if (start >= 0)
            {
                errors.Add($"Dependency cycle: {string.Join(" -> ", path.Skip(start).Append(target.Name))}.");
                return;
            }

            if (!visited.Add(target.Name))
                return;

            path.Add(target.Name);
            foreach (var dependency in target.DependsOn)
            {
                if (targets.TryGetValue(dependency, out var next))
                    FindCycles(next);
            }
            path.RemoveAt(path.Count - 1);
        }
    }

    private static void AddWithDependencies(Definition target, Dictionary<string, Definition> targets, List<Definition> plan)
    {
        if (plan.Contains(target))
            return;

        foreach (var dependency in target.DependsOn)
            AddWithDependencies(targets[dependency], targets, plan);

        plan.Add(target);
    }
}

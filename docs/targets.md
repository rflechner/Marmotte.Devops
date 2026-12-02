# Targets

Targets are optional: a script can run its steps with plain C# control flow. When a build has several steps that you want to run separately, `Target` names a step, declares its dependencies and provides its action, and `RunTarget` selects the entry point from the command line and resolves the dependency graph.

```csharp
using static Marmotte.Devops.Build.Targets;

Target("Restore", () => Dotnet.Restore());
Target("Build", ["Restore"], () => Dotnet.Build());
Target("Test", ["Build"], () => Dotnet.Test());

return await RunTarget(args, defaultTarget: "Test");
```

Targets run one after another; there is no parallel execution or incremental build engine.

## Declare a target

| Feature | Behavior |
| --- | --- |
| Names | Unique, compared case-insensitively. |
| Dependencies | Named by target, in any case, and declared in any order. They run depth first, in the order given, before the target. A target reached through several paths runs once. |
| Actions | Synchronous (`Action`) or asynchronous (`Func<Task>`), with or without the build `CancellationToken` as parameter. An action fails the build by throwing. A lambda returning `ShellExecuteResult` or `Task<ShellExecuteResult>` fails the build when the command fails or cannot start. A target without an action only groups its dependencies. |
| `when` | Evaluated right before the target runs, after its dependencies. When it returns `false`, the target is skipped, but its dependencies still run. |

An action that runs several commands checks each result itself. `ThrowIfNotFailedAsync` awaits a command and throws when it failed or could not start:

```csharp
Target("Pack", ["Test"], async cancellationToken =>
{
    foreach (var project in projects)
        await Dotnet.Pack(o => o with { Project = project, Output = packagesDirectory },
            cancellationToken: cancellationToken).ThrowIfNotFailedAsync();
});
```

## Conditional targets

Add a `when` condition to run a target only in some cases. For example, before the call to `RunTarget`:

```csharp
Target("ListPackages", ["Pack"], () =>
{
    foreach (var package in (packagesDirectory / "*.nupkg").GetChildren())
        Console.WriteLine(package);
}, when: () => args.Contains("--list-packages"));
```

Select it with `dotnet run --file build.cs -- --target ListPackages --list-packages`. Without `--list-packages`, its dependencies still run, but its action is skipped. For options with values, read them with [`Args`](command-line-arguments.md).

## Run a target

`RunTarget(args, defaultTarget, cancellationToken)` runs the target named by `--target <name>` (case-insensitive), or `defaultTarget`. It also reads `--plan` and `--no-deps`. Other arguments are ignored, so the script can read its own options. It returns `0` on success and `1` on failure, cancellation or unknown target, ready to `return await` from the script.

```sh
dotnet run --file build.cs                              # the default target and its dependencies
dotnet run --file build.cs -- --target Build            # Build and its dependencies
dotnet run --file build.cs -- --target Test --no-deps   # Test alone, without its dependencies
dotnet run --file build.cs -- --plan                    # print the plan without running targets
```

`RunTarget(name, cancellationToken)` runs a target by name, without reading the command line. `RunTarget(name, skipDependencies: true, cancellationToken)` runs it without its dependencies.

Each target has a numbered section, followed by its status and elapsed time. The final summary lists every
target in execution order with its status and duration, including targets skipped by a condition and targets
not reached after a failure or cancellation. Command output and live displays such as `Dotnet.Test` remain
inside the current target's section. The same layout stays readable in redirected output without ANSI colors.
The console output and error streams are flushed at each target's start and completion, and after the final
summary, so CI agents can receive these messages while the build is running.

## Run a target without its dependencies

`--no-deps` runs the selected target alone. Use it to debug a target once its dependencies have run: for example, run the tests again without cleaning, restoring and building first.

```sh
dotnet run --file build.cs -- --target Test --no-deps
```

The build lists the dependencies it leaves out:

```text
Targets: Test
Skipping dependencies: Clean, Restore, Build.

── 1/1 · Test ────────────────────────────
```

Only the dependencies are skipped. Every declared target is still [validated](#validation), and the target's own `when` condition is still evaluated. Nothing checks that the dependencies ran before: when their outputs are missing or stale, the target fails or uses them as they are. Run the full build before you publish anything.

With `--plan`, `--no-deps` prints the same dependency tree, but the execution order only contains the selected target, followed by the dependencies it skips.

## Print the plan

`--plan` prints the dependency tree of the selected target, marks targets that have a `when` condition, and lists the execution order. For the `Pack` target of the [getting started](getting-started.md) script:

```text
Pack
└── Test
    └── Build
        ├── Clean
        └── Restore
Execution order: Clean, Restore, Build, Test, Pack
```

A target shared by several targets appears under each of them in the tree, but runs once.

With `--plan --no-deps`, the tree is unchanged, and the last lines become:

```text
Execution order: Pack
Skipped with --no-deps: Clean, Restore, Build, Test
```

## Validation

Before running anything, or printing the plan, `RunTarget` checks every declared target, not only the selected one. It reports duplicate names (ignoring case), dependencies on undeclared targets and dependency cycles together, then returns `1`:

```text
Invalid targets:
  - Target Deploy depends on unknown target Tset.
  - Dependency cycle: Build -> Test -> Build.
```

Once the build has started, the first failure stops it and prints the exception.

## Cancellation

Press Ctrl+C to cancel a running build: `RunTarget(args, defaultTarget)` cancels the token passed to the actions, so commands started with it are killed, the remaining targets are skipped, and the script returns `1`. `SIGTERM`, sent by CI runners when a job is canceled, does the same. Press Ctrl+C again to terminate the script at once.

Pass the token to the commands, as in `cancellationToken => Dotnet.Test(cancellationToken: cancellationToken)`, so they stop with the build. The optional `cancellationToken` parameter of `RunTarget` is linked to the same token, to cancel the build from your own code.

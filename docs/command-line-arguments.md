# Command-line arguments

Arguments after `--` reach the script: in `dotnet run --file build.cs -- --publish --version 1.2.3`, the script receives `--publish --version 1.2.3` in `args`. `Args` reads them as typed options.

```csharp
using Marmotte.Devops;

// build.cs --version 1.2.3 --publish -t Pack --retries 3
var options = Args.ParseCommandLineArgs(args);
var version = options.GetString("--version");                         // "1.2.3"
var publish = options.GetBool("--publish");                           // true
var target = options.GetStringOrDefault(["--target", "-t"], "Build"); // "Pack"
var retries = options.GetInt("--retries", "-r");                      // 3
```

`Args.CommandLineArgs` holds the options of the current process, parsed once, for code that does not have access to `args`.

## Environment variables

Use `Env.GetRequired` for configuration that must be exported to the script's
process, such as a token supplied by a CI secret:

```csharp
using Marmotte.Devops;

var token = Env.GetRequired("MARMOTTE_DEVOPS_IA_TOKEN");
```

It returns the value unchanged, or throws `InvalidOperationException` naming
the variable when it is absent, empty or whitespace. Each call reads the current
process environment. For optional variables, use `Environment.GetEnvironmentVariable`
with a default value as needed.

## Syntax

- An argument is an option name when it starts with `--`, or with a single `-` followed by a letter, such as `-p`. The next argument is its value, unless it is also an option name or there is none: the option is then a flag, and its value is the empty string.
- `-5`, `-0.25` and `-` are not option names, so they can be values.
- An option can carry its value after an `=`: `--version=1.2.3`. The name ends at the first `=`, so the value can contain more of them (`--property=Version=1.2.3`), be empty (`--suffix=`), or look like an option name (`--forward=-v`).
- Option names keep their prefix and are compared case-sensitively, so `-p` and `-P` are different options. `-abc` is the option `-abc`, not `-a -b -c`.
- When an option is given several times, the last value wins.
- Positional arguments, which are neither an option name nor its value, are ignored.

## Windows-style options

Scripts can opt in to a slash followed by a letter as an option prefix.
Pass the prefixed names to the same typed getters.

```csharp
var options = Args.ParseCommandLineArgs(args, allowSlashOptions: true);
var uninstall = options.GetBool("--uninstall", "-u", "/uninstall");
```

By default, `--output /tmp` uses `/tmp` as a path. With slash options enabled,
write `--output=/tmp` to keep the path as a value.

## Typed getters

Every getter takes the option name, then its aliases, such as `"--port", "-p"`; the first of them given on the command line is used. Each type has two getters:

| Getter | When the option is missing |
| --- | --- |
| `GetString`, `GetInt`, `GetFloat`, `GetDecimal` | Throws a `CommandLineArgsException`. |
| `GetStringOrDefault`, `GetIntOrDefault`, `GetBoolOrDefault`, `GetFloatOrDefault`, `GetDecimalOrDefault` | Returns the default value, given after a single name or a collection of names: `GetIntOrDefault(["--port", "-p"], 22)`. |
| `GetBool` | Returns `false`: a missing switch is off. |

Numbers are parsed with the invariant culture, so the decimal separator is always `.`. A value with the wrong format throws a `CommandLineArgsException` that names the option, such as `-p should be an integer but value is "abc".`, even when a default value is given.

`CommandLineOptions` is also a read-only dictionary of the raw values, by option name including its prefix.

## With targets

[`RunTarget`](targets.md) reads `--target`, `--plan` and `--no-deps`, and ignores the other arguments. Read your own options with `Args`, before declaring the targets:

```csharp
var options = Args.ParseCommandLineArgs(args);
var publish = options.GetBool("--publish");

Target("Publish", ["Pack"], () => PushPackages(), when: () => publish);

return await RunTarget(args, defaultTarget: "Publish");
```

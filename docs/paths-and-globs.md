# Paths and globs

`PathInfo` composes paths with the `/` operator, checks files and directories, and enumerates glob matches.

```csharp
using Marmotte.Devops;

PathInfo root = Runtime.GetScriptDirectory();
PathInfo source = root / "src";
PathInfo project = source / "Marmotte.Devops.Build" / "Marmotte.Devops.Build.csproj";

Console.WriteLine(project.IsFile);

foreach (var file in (source / "**" / "*.cs").GetChildren())
    Console.WriteLine(file);
```

`Runtime.GetScriptDirectory()` returns the directory of the script being run, so paths do not depend on the caller's working directory. `PathInfo.CurrentDirectory` is the working directory of the process.

## Compose paths

`PathInfo` converts implicitly to and from `string`, so it can be passed to any .NET API that takes a path. It normalizes the platform's alternate directory separator and trims a trailing separator, preserving filesystem roots.

`/` puts the right-hand path inside the left-hand one: a leading separator only separates them, so `root / "/**"` is `root/**` on every platform, not the root of the drive. A right-hand path with a drive or a share, such as `C:app`, cannot be inside another path: `/` throws an `ArgumentException`.

| Member | Value |
| --- | --- |
| `IsFile`, `IsDirectory` | Whether the path exists as a file or a directory. |
| `IsAbsolute`, `IsRelative` | Whether the path is rooted. |
| `IsGlob` | Whether the path contains a wildcard. |
| `Name`, `NameWithoutExtension` | The last segment of the path, with or without its extension. |

## Enumerate globs

| Pattern | Matches |
| --- | --- |
| `src / "*.cs"` | C# files directly under `src`. |
| `src / "?est.cs"` | Names with exactly one character before `est.cs`. |
| `src / "*" / "*.csproj"` | Project files one directory below `src`. |
| `src / "**" / "*.cs"` | C# files at any depth under `src`, including directly inside it. |
| `src / "**"` | All descendant files and directories. |

Here, `src` represents a `PathInfo` variable. `GetChildren()` enumerates lazily, returns direct children for an ordinary directory, and returns no entries for a file or a missing path. Results include files and directories where the pattern permits, include hidden entries, and have no guaranteed order. Relative patterns produce relative paths. Wildcard matching uses the platform's default case sensitivity.

Filter the results with LINQ, for example to keep only files:

```csharp
PathInfo[] packages = (packagesDirectory / "*.nupkg").GetChildren()
    .Where(path => path.IsFile && !path.Name.EndsWith(".symbols.nupkg", StringComparison.OrdinalIgnoreCase))
    .ToArray();
```

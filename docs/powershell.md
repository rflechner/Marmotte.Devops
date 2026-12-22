# Generate PowerShell wrappers for a deployment

`Marmotte.Devops.PowerShell.Generator` is a .NET 11 tool. It reads command metadata
from a PowerShell module and writes C# methods into your project. You choose the
modules and commands. The generated code uses `PowerShellCommand` from
`Marmotte.Devops.Deploy` and runs through either an SSH or a WinRM session.

## Install and choose commands

Install the tool locally in the repository that owns your deployment script.
Use a package source that contains the generator and the matching deployment library.
Commit the tool manifest so other contributors can run `dotnet tool restore`.

```sh
dotnet tool install --local Marmotte.Devops.PowerShell.Generator
dotnet tool run marmotte-ps -- --module Microsoft.PowerShell.Utility --command Get-FileHash,Get-Date
dotnet tool run marmotte-ps -- --module Microsoft.PowerShell.Management --command Get-Content,Test-Path,Get-ChildItem
```

By default the tool uses Windows PowerShell on Windows and `pwsh` elsewhere.
Choose the same PowerShell edition and module version that the target uses.
The tool imports the requested module for inspection, so use trusted modules.
It does not run the selected commands.

On a Windows machine with the corresponding IIS management modules, choose
commands from [WebAdministration](https://learn.microsoft.com/powershell/module/webadministration/)
or [IISAdministration](https://learn.microsoft.com/powershell/module/iisadministration/).

```sh
dotnet tool run marmotte-ps -- --module WebAdministration --command Get-Website,Restart-WebAppPool --class Iis
dotnet tool run marmotte-ps -- --module IISAdministration --command Get-IISSite,Get-IISAppPool
```

Run once per module. Repeat `--command` or use a comma-separated list. Omit
`--command` to include all supported commands in that module. Each run replaces
the selection for its class, so include all the commands you want to keep.
The default class name comes from the last segment of the module name.
Use `--class` to distinguish modules with the same short name, and `--output DIR`
to change the default `Generated` directory.

## Use the generated methods

An SDK project includes generated files under its project directory automatically.
For a file-based app, include each file you use. This example references
`Marmotte.Deploy.Unix`, which brings in `Marmotte.Devops.Deploy`.

```csharp
#:package Marmotte.Deploy.Unix
#:include "Generated/Ps.Utility.g.cs"
#:include "Generated/Ps.Iis.g.cs"

using Marmotte.Deploy.Unix;
using Marmotte.Devops.Deploy;

Remote<string> Steps() =>
    from site in Ps.Iis.GetWebsite(name: "Store").ExpandProperty("Name").AsStep()
    from hash in Ps.Utility.GetFileHashByLiteralPath(
        [@"C:\Apps\Store.zip"], algorithm: Ps.Utility.GetFileHashAlgorithm.SHA256)
        .ExpandProperty("Hash").AsStep()
    select $"{site} {hash}";

Console.WriteLine(Deploy.ShowPlan(Steps));
Console.WriteLine(await Deploy.Run(() => Ssh.Open("deploy", "web01"), Steps));
```

To run one command directly, pass an `IRemoteSession` to `Invoke`.

```csharp
var content = await Ps.Management.GetContentByLiteralPath(
    [@"C:\Apps\Store\appsettings.json"], raw: true).Invoke(session, cancellationToken);
```

`Invoke` returns text. `ExpandProperty` selects a property on the target before
the result is converted to text. `AsStep` defers execution and shows only the
command name in a plan. Its optional preview value defaults to an empty string.
The target needs the selected module and a PowerShell-capable session.

## Query results with LINQ

Generate `Get-Service` from `Microsoft.PowerShell.Management` with `--class WindowsServices`.
The generated command exposes `Name`, `DisplayName`, `Status` and `StartType`.

```csharp
var matches = await session.Run(
    from service in Ps.WindowsServices.GetService()
    where service.Name == "MarmotteWorker"
    select new { service.DisplayName, service.Status });
```

`Run` accepts a typed command or a LINQ query. It executes the command once and
returns a list. C# evaluates filters and projections locally. Use command
parameters to limit the results on the target.

## Match multiple output types

The generator reads `(Get-Command ...).OutputType`. A single supported type
produces a `PowerShellCommand<T>`, such as `PowerShellCommand<bool>` for
`Test-Path`. Multiple supported types produce a C# union for each output item.
For example, one `Get-ChildItem` call can return both files and directories.

```csharp
var entries = await session.Run(Ps.Management.GetChildItem(path: [@"C:\Apps"]));
foreach (var entry in entries)
{
    switch (entry)
    {
        case Ps.Management.FileInfo file:
            Console.WriteLine($"{file.Name} ({file.Length} bytes)");
            break;
        case Ps.Management.DirectoryInfo directory:
            Console.WriteLine($"{directory.Name}/");
            break;
    }
}

var date = (await session.Run(Ps.Utility.GetDate())).Single();
var formatted = (await session.Run(Ps.Utility.GetDate(format: "o"))).Single();
if (date is DateTime value && formatted is string text)
    Console.WriteLine($"{value.Year} — {text}");
```

PowerShell sends the actual type with each value. The generated
`GetDateResult(DateTime, string)` union preserves a formatted string even
when it looks like an ISO date. File, directory and service records contain
snapshots of properties read on the target. Enum properties arrive as strings.

The generator supports strings, booleans, numeric scalars, `DateTime`,
`DateTimeOffset`, `TimeSpan`, `Guid` and the three record types above.
If the output types are missing or any type is unsupported, the wrapper keeps
the plain `PowerShellCommand` API. You can supply a flat record with
`.AsQuery<MyRow>()` or use `.Invoke(session)` for text.

PowerShell can emit a type missing from its metadata. A typed query reports
that mismatch. For example, `Get-ChildItem -Name` emits strings, so use
`await session.Run(Ps.Management.GetChildItem(name: true).AsQuery<string>())`.

## Regenerate without installing modules in CI

Save metadata on a machine that has the module. Then use that file on any
build agent. The second command checks the generated code without writing it.

```sh
dotnet tool run marmotte-ps -- --module WebAdministration --class Iis --command Get-Website,Restart-WebAppPool --save-metadata modules/iis.json
dotnet tool run marmotte-ps -- --input modules/iis.json --class Iis --check
```

Commit the signatures and generated files alongside your script. Re-export
older metadata to capture `OutputTypes` for typed queries. To regenerate
from the saved signatures, omit `--check`. To inspect a different host executable,
pass `--shell pwsh` or an executable path with `--module`.

## Parameter coverage

The default supported parameter set gets the command name. Other sets get a
`By<SetName>` suffix, for example `GetFileHashByLiteralPath`. Required parameters
come first. Omitted options retain PowerShell defaults. Explicit `false` and
zero are preserved. Enums and string validation sets with C# identifiers offer
completion for values. Flags accept comma-separated names as strings.

The tool supports common scalars, arrays and JSON-compatible object arguments.
It omits common PowerShell parameters and reports unsupported types. A set that
requires a live object such as a stream or a session is skipped. Use
`IRemoteSession.InvokePowerShell` when you need custom object construction,
provider-specific behavior or a pipeline.

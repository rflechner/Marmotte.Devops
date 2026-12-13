# Marmotte.Devops for Visual Studio

Open a C# build script in Visual Studio 2022 17.14 or Visual Studio 2026 on Windows x64. Click **▶** beside a target to run it with dependencies, run it with `--no-deps`, or show its plan. Ctrl+click a dependency string to jump to its declaration. Hover over a squiggle to inspect an unknown dependency, duplicate name or dependency cycle.

**Show plan** opens a separate window for the script. Switch between Tree and Grid, select a target to see the execution order, and use zoom or 3D controls. The view shares its HTML, CSS, JavaScript and artwork with VS Code and Rider. WebView2 Runtime is required.

**Run** asks before saving and executing the file. Only accept for trusted scripts. The extension runs `dotnet run --file <script> -- --target <name>` in the script directory using the x64 SDK under Program Files. Install the SDK your script needs (.NET 11 for this repository) and forward arguments to `RunTarget(args, defaultTarget: "…")`. The output area shows recent log lines. Runners supporting `MARMOTTE_TARGET_PROGRESS` also report individual outcomes and timings. **Stop** terminates the process tree. Closing the window leaves the build running and ends access to its controls.

Roslyn inspects direct top-level calls in the open file, including static imports, aliases and qualified calls. Names and dependencies must be string literals, with dependencies in collections or arrays. The preview reads up to 200 target declarations and never runs the file. Computed registrations, helper files and runtime conditions can change the actual plan.

## Install and test

Download the **marmotte-targets-visualstudio** artifact from the **Test Visual Studio extension** workflow, extract the ZIP, close Visual Studio and double-click the VSIX. This is a local preview, unsigned and unpublished.

To build from source on Windows x64, install the .NET 10 SDK and run these commands from `extensions/visualstudio`.

```sh
dotnet run --project tests -c Release
dotnet run --file package.cs
```

The versioned VSIX appears in the current folder. `package.cs` uses `Microsoft.VSSDK.BuildTools` from NuGet to generate the VSIX v3 installation metadata, including the editor and C# prerequisites. The extension targets .NET Framework 4.7.2 and uses Visual Studio's editor, Roslyn and Newtonsoft.Json assemblies.

For a smoke test, open `build-website.cs`. Ctrl+click `"Clean"` in the dependencies of Generate. Rename the dependency to an unknown target, check the underline and undo. Open the plan for Generate and check Clean appears first. Try canceling the run prompt, then run Generate in a trusted checkout. Verify the log and timings. Run only Generate and check that Clean is excluded. Run Serve and try Stop.

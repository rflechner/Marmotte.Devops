# Marmotte.Devops for Visual Studio

Open a C# build script in Visual Studio 2022 17.14 or Visual Studio 2026 on Windows x64. Click **▶** beside a target to run it with dependencies, run it with `--no-deps`, or show its plan. Ctrl+click a dependency string to jump to its declaration. Hover over a squiggle to inspect an unknown dependency, duplicate name or dependency cycle.

**Show plan** opens a native WPF window that follows the Visual Studio theme. Filter targets with **Ctrl+F**. Choose **Run order** for the numbered steps or **Dependencies** for the hierarchy. A shared dependency keeps its original step number and appears with ↗ on subsequent visits. Double-click a step or press **Enter** to inspect its plan. Use **Ctrl++**, **Ctrl+-** and **Ctrl+0** to adjust the step text size.

**Marmottes** shows the same execution order as a winding alpine trail. Follow the arrows between numbered cards to see each step's status and duration. The hiking marmot walks while a build runs, unless Windows animations are disabled. You can switch views during a run. WPF renders the trail using the artwork bundled in the extension.

**Run** includes dependencies. **Run only** previews a single step and passes `--no-deps`. Review the target and script path in the confirmation area. Choose **Save & run** only if you trust the script and project, or press **Esc** to cancel. The extension runs `dotnet run --file <script> -- --target <name>` in the script directory using the x64 SDK under Program Files. Install the SDK your script needs (.NET 11 for this repository) and forward arguments to `RunTarget(args, defaultTarget: "…")`.

**Output** opens when a run starts. Drag the divider to resize it or click **Output** to collapse it. Runners supporting `MARMOTTE_TARGET_PROGRESS` also report individual outcomes and timings. **Stop** terminates the process tree. Closing the window leaves the build running and ends access to its controls.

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

# Marmotte.Devops for Visual Studio

Open a C# build script in Visual Studio 2022 17.14 or Visual Studio 2026 on Windows x64. Click **▶** beside a target to run it with dependencies, run it with `--no-deps`, or show its plan. Ctrl+click a dependency string to jump to its declaration. Hover over a squiggle to inspect an unknown dependency, duplicate name or dependency cycle.

**Show plan** opens a WPF document tab next to the script. Selecting another target from the same editor reuses the tab. Filter targets with **Ctrl+F**.

**Dependencies** opens by default. Each card shows the target, its execution number, status and duration. Follow the lines down to its prerequisites. Click a target name to inspect its plan or use **Run** and **Run only** directly on a card. A shared dependency appears once, with ↗ links from other branches. Use **Ctrl+wheel** to zoom, **Ctrl+0** to reset or **Fit** to see the whole tree.

**Run order** lists the numbered steps. Double-click a step or press **Enter** to inspect its plan. Use **Ctrl++**, **Ctrl+-** and **Ctrl+0** to adjust the step text size.

**Marmottes** shows the same execution order as a winding alpine trail. Follow the arrows between numbered cards to see each step's status and duration. The hiking marmot walks while a build runs, unless Windows animations are disabled. You can switch views during a run. WPF renders the trail using the artwork bundled in the extension.

**Run** includes dependencies. **Run only** previews a single step and passes `--no-deps`. Review the target and script path in the confirmation area. Choose **Save & run** only if you trust the script and project, or press **Esc** to cancel.

Select **Don't ask again for this script** before confirming to skip the prompt for all targets in that file, even after restarting Visual Studio. The extension asks again for unsaved edits, a different path or changed file contents. The check covers only the script itself. Changes to other project files, imported code or packages do not trigger a new prompt. To reset all approvals, delete the `.sha256` files in `%LOCALAPPDATA%\Marmotte.Devops\VisualStudio\TrustedScripts`. These files store hashes of the path and contents.

The extension runs `dotnet run --file <script> -- --target <name>` in the script directory using the x64 SDK under Program Files. Install the SDK your script needs (.NET 11 for this repository) and forward arguments to `RunTarget(args, defaultTarget: "…")`.

The **Visual Studio terminal** opens a dedicated session for the target. The bundled `Marmotte.Terminal.exe` starts the SDK directly, so the script can read input and write color output. Click **Terminal** in the plan to return to the session. Press any key after the command finishes to close it. Starting another target in the same plan replaces its previous terminal. **Stop** closes the running terminal. Closing the plan tab leaves the build running.

Runners supporting `MARMOTTE_TARGET_PROGRESS` also report individual outcomes and timings on the cards. If the terminal service is unavailable before launch, the plan uses its built-in **Output** pane. A failed launch request is never retried automatically.

Roslyn inspects direct top-level calls in the open file, including static imports, aliases and qualified calls. Names and dependencies must be string literals, with dependencies in collections or arrays. The preview reads up to 200 target declarations and never runs the file. Computed registrations, helper files and runtime conditions can change the actual plan.

## Install and test

Download the Visual Studio VSIX from the [installation guide](https://rflechner.github.io/Marmotte.Devops/visualstudio.html) or the [GitHub Releases](https://github.com/rflechner/Marmotte.Devops/releases) assets, close Visual Studio, and double-click the VSIX. It is unsigned and is not published in the Marketplace. If the desired build is only available in CI, download **marmotte-targets-visualstudio** from **Test Visual Studio extension** and extract the ZIP first.

To build from source on Windows x64, install the .NET 10 SDK and run these commands from `extensions/visualstudio`.

```sh
dotnet run --project tests -c Release
dotnet run --file package.cs
```

The versioned VSIX appears in the current folder. `package.cs` uses `Microsoft.VSSDK.BuildTools` from NuGet to generate the VSIX v3 installation metadata, including the editor and C# prerequisites. The extension targets .NET Framework 4.7.2 and uses Visual Studio's editor, Roslyn and Newtonsoft.Json assemblies.

For a smoke test, open `build-website.cs`. Ctrl+click `"Clean"` in the dependencies of Generate. Rename the dependency to an unknown target, check the underline and undo. Open the plan for Generate and check that the new tab connects Generate to Clean, numbered 01. Try canceling the run prompt, then run Generate in a trusted checkout with **Don't ask again for this script** selected. Verify the terminal log and card timings. Reopen the plan and run only Generate. Check that the prompt is skipped and Clean is excluded. Run Serve and try Stop. Add a comment to the script and check that the next run asks for confirmation before saving.

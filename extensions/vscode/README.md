# Marmotte Targets for VS Code

Run and navigate [Marmotte.Devops](https://github.com/rflechner/Marmotte.Devops) targets from a C# build script.

- **Run target.** Open a script from a trusted workspace folder. Click **Run …** above a `Target(...)` declaration to run that target and its dependencies in a VS Code task terminal. The extension saves the script before starting `dotnet run --file <script> -- --target <name>` from the script's directory.
- **Run without dependencies.** Click **Run … --no-deps** next to the regular Run action to run just that target. For example, **Run Test --no-deps** skips the prerequisites of `Test`.
- **Show plan.** Click **Show plan** above a target to see its dependency tree. The full tree stays visible. Numbers show execution order and gray tiles sit outside the selected plan. Running any tile highlights its plan. **Run only** highlights just that tile. Shared dependencies have one tile and clickable references. Select **All targets** to clear the highlighting or **Grid** to switch back to a flat layout. Click a tile title or dependency to focus its plan. **Run** includes dependencies and **Run only** passes `--no-deps`. Both actions use the same save and workspace trust checks as the editor buttons.
- **Go to a dependency.** Ctrl+click (Cmd+click on macOS, with VS Code's default modifier) a literal dependency such as `"Build"` in `Target("Test", ["Build"], RunTests)`. You can also use **Go to Definition** (F12).
- **Check the graph while editing.** Unknown dependencies, case-insensitive duplicate target names, and dependency cycles appear in **Problems** and in the script. Navigation and diagnostics do not run the script and are available in Restricted Mode.

Opening a plan reads the current editor contents without executing the script. The preview updates as you edit. Dynamic registrations, computed dependencies and runtime conditions can change what runs. For the resolved graph, use `dotnet run --file build.cs -- --target Test --plan` in a trusted repository.

## Plan controls

Use **−** and **+** to zoom the tree or grid from 50% to 180%. Click the percentage to reset to 100%. Toggle **3D** to switch between raised and flat tiles. The panel remembers these settings when you switch tabs.

## Live results

Start a run from a plan tile to follow each step in Tree or Grid view. A hiking marmot and a live timer mark the active target. When the runner reports a duration, the tile shows the time spent on that target alone, excluding dependencies. A green check marks success and a red cross marks failure. Skipped and canceled targets have separate labels. Unreached targets stay unmarked. Starting a new run clears the previous results. Click **Stop** on the active tile to cancel the entire task, including the remaining targets. Completed steps keep their results. During startup, **Stop** appears on the requested target.

Closing the panel stops tracking and leaves the VS Code task running.

Per-target updates require a build script using a version of `Marmotte.Devops.Build` that supports `MARMOTTE_TARGET_PROGRESS`. The extension supplies a temporary file for that run and removes it when tracking ends. Older runners still report the overall task outcome through VS Code. The terminal keeps the full build log.

## Requirements and scope

- VS Code 1.96 or later. Running targets requires the .NET SDK needed by your file-based C# script and `dotnet` on `PATH`. The repository's own scripts require the .NET 11 SDK.
- The script should forward its command-line arguments to Marmotte with `RunTarget(args, defaultTarget: "…")`.
- This version analyzes direct, top-level declarations in the current file. It recognizes `using static Marmotte.Devops.Build.Targets`, namespace-qualified calls, and aliases of `Marmotte.Devops.Build.Targets`. It reads literal names and literal dependencies in collection expressions and arrays. It does not evaluate variables, helper methods, conditional registrations, or other C# expressions. If it sees a registration it cannot resolve, it omits unknown-dependency errors to avoid misleading results. The Marmotte runner remains authoritative when the script runs.

## Try the extension locally

From `extensions/vscode`, using Node.js 24:

```sh
npm ci
npm test
npx --yes @vscode/vsce@4.1.1 package
code --install-extension marmotte-targets-0.3.4.vsix
```

Open the Marmotte.Devops workspace and try **Run Test** in `build.cs`. For a quicker syntax-only smoke test, open `build-website.cs` and use **Go to Definition** on `"Clean"` in the `Generate` dependencies. Change that dependency to an unknown name to see a diagnostic, then undo the edit.

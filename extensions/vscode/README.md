# Marmotte Targets for VS Code

Run and navigate [Marmotte.Devops](https://github.com/rflechner/Marmotte.Devops) targets from a C# build script.

- **Run target.** Open a script from a trusted workspace folder. Click **Run …** above a `Target(...)` declaration to run that target and its dependencies in a VS Code task terminal. The extension saves the script before starting `dotnet run --file <script> -- --target <name>` from the script's directory.
- **Run without dependencies.** Click **Run … --no-deps** next to the regular Run action to run just that target. For example, **Run Test --no-deps** skips the prerequisites of `Test`.
- **Show plan.** Click **Show plan** above a target to see its dependency tree. The selected target sits above its dependencies. Numbers show execution order. Shared dependencies have one tile and clickable references. Select **All targets** to see every tree or **Grid** to switch back to a flat layout. Click a tile title or dependency to focus its plan. **Run** includes dependencies and **Run only** passes `--no-deps`. Both actions use the same save and workspace trust checks as the editor buttons.
- **Go to a dependency.** Ctrl+click (Cmd+click on macOS, with VS Code's default modifier) a literal dependency such as `"Build"` in `Target("Test", ["Build"], RunTests)`. You can also use **Go to Definition** (F12).
- **Check the graph while editing.** Unknown dependencies, case-insensitive duplicate target names, and dependency cycles appear in **Problems** and in the script. Navigation and diagnostics do not run the script and are available in Restricted Mode.

Opening a plan reads the current editor contents without executing the script. The preview updates as you edit. Dynamic registrations, computed dependencies and runtime conditions can change what runs. For the resolved graph, use `dotnet run --file build.cs -- --target Test --plan` in a trusted repository.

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
code --install-extension marmotte-targets-0.2.1.vsix
```

Open the Marmotte.Devops workspace and try **Run Test** in `build.cs`. For a quicker syntax-only smoke test, open `build-website.cs` and use **Go to Definition** on `"Clean"` in the `Generate` dependencies. Change that dependency to an unknown name to see a diagnostic, then undo the edit.

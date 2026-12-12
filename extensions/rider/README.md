# Marmotte.Devops for JetBrains Rider

Run, inspect, and navigate [Marmotte.Devops](https://github.com/rflechner/Marmotte.Devops) build targets without leaving Rider.

Open **Marmotte.Devops** to follow the active editor. The panel shows the script path and loads its plan when the file calls Marmotte's `RunTarget(...)`. A file that only registers targets is treated as a helper. For other files, Rider looks for a valid `build.cs` at the project root, then in subfolders by increasing depth and alphabetical order. If no build is found, the panel says so.

- Click the green **Run** icon next to a `Target(...)` declaration. Choose **Run** to include dependencies, **Run … --no-deps** to skip them, or **Show plan** to open the plan tool window.
- Ctrl+click a literal dependency such as `"Build"` in `Target("Test", ["Build"], RunTests)` to jump to its declaration. Use Cmd+click on macOS, or Rider's **Go to Declaration** action.
- Unknown dependencies, case-insensitive duplicate names, and cycles are highlighted in the script. Analysis and navigation do not execute the script.
- The interactive plan shows all targets in tree or grid view. Select a target to highlight and number its execution order. Shared dependencies have a single tile with cross-links. Zoom and toggle tile depth with the toolbar.
- Start a run from a tile to see the active target, timings, and individual outcomes. **Stop** cancels the entire run. The Rider **Run** tool window captures the full output. Closing the plan or switching scripts does not stop the process.

The plugin saves the script before invoking `dotnet run --file <script> -- --target <name>` in the script's directory. It only runs scripts in a trusted project and requires `dotnet` on `PATH` with the SDK needed by that script. The repository's own scripts require the .NET 11 SDK. Scripts should forward arguments via `RunTarget(args, defaultTarget: "…")`.

The preview examines direct, top-level C# calls in the current file, including static imports, aliases, and fully qualified calls. It resolves literal names and literal dependencies in collections and arrays. It does not evaluate arbitrary C# or resolve registrations from other files. The Marmotte runner is authoritative. Use `dotnet run --file build.cs -- --target Test --plan` to see the runtime graph.

Per-target results require a runner that understands `MARMOTTE_TARGET_PROGRESS`. Older versions still report the overall result and log. The plan uses Rider's bundled browser, with the same assets as the VS Code extension.

## Install from disk

Download `marmotte-targets-rider-<version>.zip` from the assets of a [GitHub release](https://github.com/rflechner/Marmotte.Devops/releases). In Rider **Settings → Plugins**, open the gear menu, choose **Install Plugin from Disk…**, and select the downloaded ZIP without extracting it. Restart Rider if prompted. This first version targets Rider 2025.3 and later and is not published to JetBrains Marketplace.

To build it locally, use JDK 21 from `extensions/rider`:

```sh
./gradlew test buildPlugin
```

On Windows use `gradlew.bat test buildPlugin`. The plugin ZIP is in `build/distributions/`. Use `./gradlew runIde` to try it in an isolated Rider instance, or pass `-PlocalRider=/path/to/rider` to build against an existing installation.

## Smoke test

Open the repository in a trusted Rider project and open `build-website.cs`. Ctrl/Cmd-click `"Clean"` in the `Generate` dependencies, then edit it to a nonexistent name and check the diagnostic. Undo, open **Show plan** at `Generate`, and switch between Tree and Grid. Run `Generate` from its tile, confirm the console and per-target results, then try **Run only** and confirm `Clean` is excluded. In Rider's safe mode, verify the run actions cannot start the script.

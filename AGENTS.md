# AGENTS.md

## Documentation

All documentation must be written in English: README and other Markdown files, and XML doc comments (`///`) in the code.

## Naming

Public methods do not take the `Async` suffix, even when they return a `Task`: the DSL reads `await Dotnet.Publish(...)`, `await Shell.Execute(...)` and `return await RunTarget(args, "Build")`, and there is no synchronous counterpart to tell apart. This covers every public API of the libraries, including the generated `Dotnet` methods (`tools/generate-dotnet/Generate.cs` emits them this way). Private and internal helpers keep the usual `Async` suffix.

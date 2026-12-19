# Marmotte.Devops.Mcp

An MCP server for Marmotte.Devops, distributed as a .NET tool. It uses stdio
and provides documentation search, API references, guides, examples, and method
source code from an embedded knowledge index. All tools are read-only and work
without access to the repository at runtime.

See [MCP for coding agents](../../docs/mcp.md) for the user guide and client
configuration examples.

Requires the .NET 11 SDK to pack and install the tool.

## Pack and install locally

From the repository root:

```sh
dotnet pack src/Marmotte.Devops.Mcp --configuration Release --output artefacts/nugets -p:Version=0.1.0
dotnet tool install --global Marmotte.Devops.Mcp --add-source ./artefacts/nugets --version 0.1.0
```

The commands above use `0.1.0` as a local test version. If you choose another
version when packing, use that version when installing. Use `dotnet tool update`
instead of `dotnet tool install` to replace an existing installation.

The repository's `build.cs` also includes this tool in its `Pack`, `Publish`, and
`PromoteNugets` targets. Once published to your NuGet feed, install it with
`dotnet tool install --global Marmotte.Devops.Mcp`, adding `--add-source` for a
feed other than nuget.org.

## Connect an MCP client

Configure your MCP client to launch the installed command:

```json
{
  "mcpServers": {
    "marmotte-devops": {
      "command": "marmotte-devops-mcp",
      "args": []
    }
  }
}
```

Ensure the .NET global tools directory is on the client's `PATH`, or use the
absolute path to the installed command. The client starts the server as a child
process and exchanges MCP messages over stdin/stdout. Logs are written to stderr.

List the available tools and call `hello_world` with `{}` to check the connection.

## Documentation tools

| Tool | Purpose | Arguments |
| --- | --- | --- |
| `get_started` | Prerequisites, a minimal build script, conventions, and links to more documentation. | `{}` |
| `search_docs` | Find APIs, guides, and samples; returns five short results by default. | `query`, optional `limit` (1–10). |
| `get_api` | Read a signature, parameters, related types, and inherited members. | `symbol`, optional `include_code` and `cursor`. |
| `read_doc` | Read a guide or C# sample returned by search. | `id`, optional `cursor`. |
| `hello_world` | Check connectivity. | `{}` |

Search accepts identifiers and task keywords, with aliases for common French
terms such as `publier`, `envoyer`, and `fichiers`. All meaningful query terms
must match; exact API names rank first. Options are grouped by their declaring
type to keep results focused. Each result includes a `readWith` field indicating
which tool to call next. The search is lexical, so short task keywords work best.

For example, call `search_docs` with `{"query":"publish project"}`, then
`get_api` with `{"symbol":"Dotnet.Publish"}`. The API response links to
`Dotnet.PublishOptions`; its members include options inherited from
`MSBuildCommandOptions` and `CommandOptions`, with their declaring types.
When a name matches several overloads, `get_api` returns `status: "ambiguous"`
and candidate sections. Select an exact candidate ID to inspect one overload.

### Inspect method implementations

Request source explicitly when public documentation is insufficient:

```json
{
  "symbol": "Dotnet.Publish",
  "include_code": true
}
```

The result includes the method declaration and body, a repository-relative source
location, and `called_method` sections. To follow a helper such as
`RunCommandAsync`, pass its returned ID to `get_api` with `include_code: true`.
Private helpers are available only by exact ID with code requested; they are
not exposed as public API search results. The server returns source text and
never executes these methods. Bodies of accessors, implicit methods, and external
dependencies are not indexed; local functions remain inside their parent body.

### Bounded responses and continuation

Results use structured content. API and document pages contain at most twelve
sections, targeting 7,000 serialized characters of section content. Long text
and code are split into ordered parts with `part` and `parts`; concatenate their
text without inserting separators to recover the complete content. A code part
may be incomplete on its own.

When `nextCursor` is non-null, call the same tool with the same arguments plus
that `cursor`. Continue until `nextCursor` is null. Cursors are tied to the query,
code option, and embedded index, and must be restarted after updating the tool.
The responses include the documented library version and source locations;
the raw XML from the index is not sent to clients.

## Test from source with dotnet run

Build the project from the repository root:

```sh
dotnet build src/Marmotte.Devops.Mcp --configuration Release
```

Then use this `mcp.json` configuration to launch the server directly from source:

```json
{
  "mcpServers": {
    "marmotte-devops": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "/absolute/path/to/Marmotte.Devops/src/Marmotte.Devops.Mcp/Marmotte.Devops.Mcp.csproj",
        "--configuration",
        "Release",
        "--no-build"
      ]
    }
  }
}
```

Replace the project path with the absolute path to your checkout, so the command
works regardless of the client's working directory. `--no-build` skips both
building and restoring, keeping their output out of the MCP stdio stream.
After changing the code, build again and restart the server in your MCP client.
Call `hello_world` with `{}` to verify the connection.

## Generate the knowledge index

The repository build has a dedicated `GenerateDocumentation` target. It runs
after `Restore` and before `Build`, and uses the same library version as the
compilation:

```sh
dotnet run --file build.cs -- --target GenerateDocumentation
```

`generate-knowledge.cs` is a standalone file-based app. From the repository root:

```sh
dotnet restore Marmotte.Devops.slnx
dotnet run --file src/Marmotte.Devops.Mcp/generate-knowledge.cs
```

The generator writes `artefacts/mcp/knowledge.json`. It locates the repository
relative to its own source file, so it can also run from another working
directory. Pass `--output` to choose another destination, and `--version` to
override the library version used by the documentation build:

```sh
dotnet run --file src/Marmotte.Devops.Mcp/generate-knowledge.cs -- --output artefacts/mcp/preview.json --version 0.2.0-preview.1
```

The JSON contains:

- `schemaVersion`: the index format version, currently `2`.
- `projects`: the published libraries (`Marmotte.Devops`,
  `Marmotte.Devops.Build`, `Marmotte.Devops.Deploy`, `Marmotte.Deploy.Unix`, and `Marmotte.Devops.Ai`), their informational
  versions, and their project paths. Informational versions can include a Git
  commit suffix.
- `entries`: API reference entries, Markdown guides, and C# examples, sorted by
  their stable IDs. API IDs are Roslyn documentation IDs, which distinguish
  overloads; guide and sample IDs contain their repository-relative paths.
- `warnings`: documentation inheritance references that could not be resolved.
- `implementations`: explicit method and constructor declarations with bodies,
  source locations, and links to calls whose implementations are also indexed.
  This includes private and internal helpers in the indexed libraries.

API entries contain a lookup name, a signature, the namespace and owning project,
declaring and base type IDs, related parameter/return type IDs, interfaces where
applicable, and source paths with one-based line numbers.
Documentation includes summaries, remarks, parameters, return values, examples,
exceptions, and cross-references. Text fields use lightweight Markdown; the
resolved XML is also retained to preserve the original markup. Undocumented
members remain in the index with empty documentation.

Roslyn loads the actual projects with their references and compilation options.
The extractor includes explicitly declared public and protected API members of
accessible types, including positional record properties. Private implementations
are kept in the separate `implementations` collection; synthesized record helpers
are excluded. Top-level `<inheritdoc>`
is resolved through explicit `cref` references, overrides, and interface
implementations, with local documentation taking precedence. Unsupported nested
`<inheritdoc>` elements or `path` selectors fail generation; unresolved references
are retained in XML and reported as warnings.

Guides come from the root README, the Markdown files directly under `docs/`, and
sample READMEs. Examples come from `samples/**/*.cs`, `build.cs`, `deploy-ssh.cs`,
`deploy-winrm.cs`, and `deploy-service.cs`. Build outputs under `bin/` and `obj/` are excluded. Guides
and samples retain their complete content, including experimental-feature notes.

Generation fails on project loading or compilation errors and leaves an existing
index untouched. Output has no timestamp or absolute source paths, so rerunning
against the same checkout and SDK produces the same JSON. The generated index is
an ignored build artifact. Roslyn dependencies belong only to the generator.

`build.cs` generates `artefacts/mcp/knowledge.json` once and passes its path to
the compilation through `McpKnowledgePath`. The MCP project embeds this index
without generating it again. If an explicitly supplied path is missing, the
build fails with an instruction to run `GenerateDocumentation`.

Direct builds of the MCP project, without `McpKnowledgePath`, regenerate an index
under its intermediate output directory using the build's `Version` property,
and embed it in the server assembly. The libraries are build inputs, not runtime
dependencies of the MCP tool. After a successful build, `dotnet pack --no-build`
packages that embedded snapshot. The installed tool needs neither source files
nor Roslyn to serve it.

## Tests

```sh
dotnet test --project tests/Marmotte.Devops.Mcp.Tests --configuration Release
```

Tests cover task search, option grouping, overload selection, inherited members,
source inspection and helper traversal, complete pagination, and invalid input.

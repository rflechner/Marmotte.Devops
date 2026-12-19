# MCP for coding agents

Marmotte.Devops.Mcp gives coding agents access to Marmotte.Devops documentation, API signatures, examples, and method source code through the Model Context Protocol (MCP).

## What it brings to your agent

When writing a build or deployment script, an agent can look up the actual API and its conventions before proposing code. The server covers `Marmotte.Devops`, `Marmotte.Devops.Build`, `Marmotte.Devops.Deploy`, `Marmotte.Deploy.Unix`, and `Marmotte.Devops.Ai`.

- **Find the right API.** Search by task or symbol, then inspect signatures, parameters, overloads, and options inherited from base types.
- **Start from working examples.** Read the project's guides and C# samples, including target dependencies, .NET commands, and deployment helpers.
- **Understand the implementation.** Request a method's declaration and body, with its source location, and follow references to internal helpers when needed.
- **Keep context focused.** Search returns short results; the agent requests details and code explicitly. Long responses are paginated.

The server runs locally over stdio: your MCP client launches it and communicates through stdin/stdout. It serves a bundled documentation snapshot without needing a repository checkout or network access at runtime. Its tools only read documentation; they do not execute builds, deployments, or the methods they return.

## Install the .NET tool

Install the **.NET 11 SDK** and use an MCP client that supports local stdio servers. For a version available on nuget.org:

```sh
dotnet tool install --global Marmotte.Devops.Mcp --prerelease
```

`--prerelease` includes preview releases. To pin the tool to the version of the libraries used by your project, replace it with `--version <package-version>`.

Releases are first published to GitHub Packages. If the version you need has not been promoted to nuget.org, configure credentials for the [GitHub NuGet feed](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry), then install from that feed:

```sh
dotnet tool install --global Marmotte.Devops.Mcp --prerelease --add-source https://nuget.pkg.github.com/rflechner/index.json
```

Use `dotnet tool update` instead of `dotnet tool install` to update an existing installation. To try unpublished changes, [run from source](#run-from-source-with-dotnet-run) or follow the [local packaging instructions](../src/Marmotte.Devops.Mcp/README.md#pack-and-install-locally).

## Configure your MCP client

### Clients using `mcpServers`

Add this entry to your client's MCP configuration file, merging it with any existing servers:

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

The file's name and location depend on your client. Select the **stdio** transport if the client asks for one. The client starts the process; there is no server URL or port to configure.

Make sure the .NET global tools directory is on the MCP client's `PATH`. If the client cannot find the command, use its absolute path: for example, `/Users/your-name/.dotnet/tools/marmotte-devops-mcp` on macOS, `/home/your-name/.dotnet/tools/marmotte-devops-mcp` on Linux, or `C:/Users/your-name/.dotnet/tools/marmotte-devops-mcp.exe` on Windows.

### VS Code

For Copilot's native configuration, use the `mcpServers` example above in the workspace-root `.mcp.json` or the user configuration `~/.copilot/mcp-config.json` (`$COPILOT_HOME/mcp-config.json` when set). Add `"type": "stdio"` to the server entry.

If you are using an existing editor-managed `.vscode/mcp.json`, its schema uses `servers` instead:

```json
{
  "servers": {
    "marmotte-devops": {
      "type": "stdio",
      "command": "marmotte-devops-mcp",
      "args": []
    }
  }
}
```

Use the configuration format for your session; see the [VS Code MCP configuration reference](https://code.visualstudio.com/docs/agents/reference/mcp-configuration) for supported locations and setup commands.

## Run from source with `dotnet run`

To test the server before installing or publishing it, build it from the repository root:

```sh
dotnet build src/Marmotte.Devops.Mcp --configuration Release
```

Then use this configuration in a client that accepts `mcpServers`:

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

Replace the project path with the absolute path to your checkout. For an editor-managed VS Code configuration, use `servers` and add `"type": "stdio"` as shown above. `dotnet` must be available on the client's `PATH` too.

Keep `--no-build`: it skips compilation and restore, keeping their output out of the MCP protocol stream. Server logs go to stderr. After changing the source or documentation, build again and restart the server in your client.

## Verify the connection and try it

Restart or reload the server in your MCP client and list its tools. Call `hello_world` with `{}` to check the connection, then ask your agent:

> Use the Marmotte.Devops MCP to write a build.cs that restores, builds, tests, and packs my solution. Read the getting-started guide and check the API options before writing the script.

Or, when investigating behavior:

> Use the Marmotte.Devops MCP to explain how Dotnet.Publish builds its command line. Inspect the method body and follow its helper methods if needed.

| Tool | What the agent gets | Example arguments |
| --- | --- | --- |
| `get_started` | Prerequisites, a minimal script, and conventions. | `{}` |
| `search_docs` | Short API, guide, and sample results with IDs to read next. | `{"query":"publish project"}` |
| `get_api` | Signature, parameter documentation, related types, and inherited members. | `{"symbol":"Dotnet.Publish"}` |
| `read_doc` | A guide or C# sample selected from search results. | `{"id":"<id returned by search_docs>"}` |
| `hello_world` | A connectivity check. | `{}` |

To inspect source, call `get_api` with `{"symbol":"Dotnet.Publish","include_code":true}`. The response includes the method body and `called_method` references: pass a helper's exact ID to `get_api` with `include_code: true` to follow it. If several overloads match, choose an exact candidate ID returned by the tool.

When `nextCursor` is present, repeat the same call with that `cursor` and unchanged arguments until it is null. Code can span several parts; the agent must read them all to recover a complete implementation.

## Keep documentation aligned with your project

The tool answers from the snapshot embedded when its package was built. Updating the source repository does not change an installed tool's documentation: install the corresponding tool version and restart the server. Responses include the documented library versions and source references so the agent can check them against your project.

The repository's build regenerates the knowledge index before compilation and embeds it in the MCP package. See [Contributing and releases](contributing.md) for the build pipeline and the [MCP project README](../src/Marmotte.Devops.Mcp/README.md#generate-the-knowledge-index) for extraction details.

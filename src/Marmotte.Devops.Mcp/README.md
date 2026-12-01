# Marmotte.Devops.Mcp

A minimal MCP server for Marmotte.Devops, distributed as a .NET tool. It uses
stdio and currently exposes one tool, `hello_world`, which takes no arguments
and returns `Hello, world! from Marmotte.Devops.`

Requires the .NET 11 SDK to pack and install the tool.

## Pack and install locally

From the repository root:

```sh
dotnet pack src/Marmotte.Devops.Mcp --configuration Release --output artefacts/nugets
dotnet tool install --global Marmotte.Devops.Mcp --add-source ./artefacts/nugets --version 0.1.0
```

The version above is the repository's default package version. If you override
it when packing, use that version when installing. Use `dotnet tool update`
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
The server does not yet expose Marmotte.Devops documentation or build commands.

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

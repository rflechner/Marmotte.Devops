using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Mcp;

[McpServerToolType]
internal sealed class HelloWorldTools
{
    [McpServerTool(Name = "hello_world", ReadOnly = true, OpenWorld = false)]
    [Description("Returns a greeting to verify that the Marmotte.Devops MCP server is connected.")]
    public static string HelloWorld() => "Hello, world! from Marmotte.Devops.";
}

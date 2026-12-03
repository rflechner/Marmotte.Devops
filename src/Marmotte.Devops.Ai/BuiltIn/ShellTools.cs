using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

[McpServerToolType]
internal sealed class ShellTools(ToolExecution execution)
{
    [McpServerTool(Name = LlmToolNames.Shell.Execute, UseStructuredContent = true, Destructive = true)]
    [Description("Run an executable in the configured working directory. Arguments are separate strings, not shell syntax. Returns exit code and captured output, including failures. Processes inherit the pipeline environment and permissions.")]
    public Task<CommandResult> Execute(
        [Description("Executable name or path, such as dotnet or git.")] string command,
        [Description("Arguments passed verbatim, one array item per argument.")] string[]? arguments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        return execution.RunAsync(LlmToolNames.Shell.Execute, token => Shell.Execute(command, arguments ?? [],
            execution.WorkingDirectory, token), cancellationToken);
    }
}

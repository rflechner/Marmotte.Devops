using System.ComponentModel;
using Marmotte.Devops.DotnetCli;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

[McpServerToolType]
internal sealed class DotnetTools(ToolExecution execution)
{
    [McpServerTool(Name = LlmToolNames.Dotnet.Execute, UseStructuredContent = true, Destructive = true)]
    [Description("Run a .NET CLI command or global option in the configured directory, such as --info or --list-sdks. Returns exit code and output, including failures. Use dedicated tools for common build operations.")]
    public Task<CommandResult> Execute(
        [Description("Command or global option, such as --info, format, or tool.")] string command,
        [Description("Additional CLI arguments, one array item per argument.")] string[]? arguments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        return execution.RunAsync(LlmToolNames.Dotnet.Execute, token => Dotnet.Execute(command, arguments, execution.WorkingDirectory, token), cancellationToken);
    }

    [McpServerTool(Name = LlmToolNames.Dotnet.Restore, UseStructuredContent = true, Destructive = true)]
    [Description("Restore NuGet dependencies for a project or solution. May access package feeds. Returns exit code and captured output.")]
    public Task<CommandResult> Restore(
        [Description("Project or solution path, relative to the configured directory. Omit for the current directory.")] string? project = null,
        CancellationToken cancellationToken = default)
        => execution.RunAsync(LlmToolNames.Dotnet.Restore, token => Dotnet.Restore(o => o with { Project = Path(project) },
            execution.WorkingDirectory, token), cancellationToken);

    [McpServerTool(Name = LlmToolNames.Dotnet.Build, UseStructuredContent = true, Destructive = true)]
    [Description("Build a project or solution using Dotnet.Build. Returns exit code, stdout and stderr even when compilation fails.")]
    public Task<CommandResult> Build(
        [Description("Project or solution path relative to the configured directory.")] string? project = null,
        string configuration = "Release", bool noRestore = false, CancellationToken cancellationToken = default)
        => execution.RunAsync(LlmToolNames.Dotnet.Build, token => Dotnet.Build(o => o with
        {
            Project = Path(project), Configuration = configuration, NoRestore = noRestore,
        }, execution.WorkingDirectory, token), cancellationToken);

    [McpServerTool(Name = LlmToolNames.Dotnet.Test, UseStructuredContent = true, Destructive = true)]
    [Description("Run tests using Dotnet.Test and Microsoft.Testing.Platform. Supply a project or a solution, not both. A nonzero exit code is returned with output so failures can be diagnosed.")]
    public Task<CommandResult> Test(
        [Description("Test project path relative to the configured directory.")] string? project = null,
        [Description("Solution path relative to the configured directory.")] string? solution = null,
        string configuration = "Release", bool noBuild = false, bool noRestore = false,
        [Description("Optional testing-platform arguments, each as a separate array item.")] string[]? arguments = null,
        CancellationToken cancellationToken = default)
    {
        if (project is not null && solution is not null)
            throw new ArgumentException("Supply a project or a solution, not both.");
        return execution.RunAsync(LlmToolNames.Dotnet.Test, token => Dotnet.Test(o => o with
        {
            Project = Path(project), Solution = Path(solution), Configuration = configuration,
            NoBuild = noBuild, NoRestore = noRestore, NoProgress = true, AdditionalArguments = arguments ?? [],
        }, execution.WorkingDirectory, token), cancellationToken);
    }

    [McpServerTool(Name = LlmToolNames.Dotnet.Pack, UseStructuredContent = true, Destructive = true)]
    [Description("Create NuGet packages with Dotnet.Pack. Produces local files; does not push packages. Returns exit code and captured output.")]
    public Task<CommandResult> Pack(string? project = null, string configuration = "Release", string? output = null,
        bool noBuild = false, bool noRestore = false, CancellationToken cancellationToken = default)
        => execution.RunAsync(LlmToolNames.Dotnet.Pack, token => Dotnet.Pack(o => o with
        {
            Project = Path(project), Configuration = configuration, Output = Path(output), NoBuild = noBuild, NoRestore = noRestore,
        }, execution.WorkingDirectory, token), cancellationToken);

    [McpServerTool(Name = LlmToolNames.Dotnet.Publish, UseStructuredContent = true, Destructive = true)]
    [Description("Publish a .NET application to local build output using Dotnet.Publish. Returns exit code and captured output. Project-defined publish targets may have additional effects.")]
    public Task<CommandResult> Publish(string? project = null, string configuration = "Release", string? output = null,
        bool noBuild = false, bool noRestore = false, CancellationToken cancellationToken = default)
        => execution.RunAsync(LlmToolNames.Dotnet.Publish, token => Dotnet.Publish(o => o with
        {
            Project = Path(project), Configuration = configuration, Output = Path(output), NoBuild = noBuild, NoRestore = noRestore,
        }, execution.WorkingDirectory, token), cancellationToken);

    private static PathInfo? Path(string? value)
    {
        if (value is null)
            return null;
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return new(value);
    }
}

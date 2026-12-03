using Marmotte.Devops.VersionControl;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

/// <summary>Creates built-in MCP tools backed by Marmotte's pipeline helpers.</summary>
/// <remarks>Only supplied tools are exposed. Process tools run with the script's permissions and environment; the working directory is not a sandbox.</remarks>
public static class LlmTools
{
    /// <summary>Combines built-in sets, annotated instances, and static MCP tool types.</summary>
    /// <param name="tools">The tool sets or classes to expose. Names must be unique across all sets.</param>
    /// <returns>A set accepted by Ask, sharing the supplied instances and built-in failure state.</returns>
    public static LlmToolSet Combine(params object[] tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        if (tools.Length == 0)
            throw new ArgumentException("Supply at least one tool set or class.", nameof(tools));
        var registered = new Dictionary<string, McpServerTool>(StringComparer.Ordinal);
        var executions = new List<ToolExecution>();
        foreach (var item in tools)
        {
            var set = LlmToolSet.From(item);
            foreach (var (name, tool) in set.Tools)
                if (!registered.TryAdd(name, tool))
                    throw new ArgumentException($"Duplicate MCP tool name: '{name}'.", nameof(tools));
            executions.AddRange(set.Executions);
        }
        return new(registered, executions);
    }

    /// <summary>Creates tools for restore, build, test, pack, publish, and other .NET CLI commands.</summary>
    /// <param name="workingDirectory">The fixed working directory, resolved when this set is created.</param>
    /// <param name="timeout">The maximum duration of each command; defaults to two minutes.</param>
    /// <param name="maxOutputCharacters">The maximum characters returned from the end of each output stream; defaults to 12000.</param>
    /// <returns>A tool set with command failure tracking.</returns>
    public static LlmToolSet Dotnet(PathInfo workingDirectory, TimeSpan? timeout = null, int maxOutputCharacters = 12000)
    {
        var execution = new ToolExecution(workingDirectory, timeout, maxOutputCharacters);
        return WithExecution(new DotnetTools(execution), execution);
    }

    /// <summary>Creates a tool that runs an executable with separate arguments through Shell.Execute.</summary>
    /// <param name="workingDirectory">The fixed working directory, resolved when this set is created.</param>
    /// <param name="timeout">The maximum duration of each command; defaults to two minutes.</param>
    /// <param name="maxOutputCharacters">The maximum characters returned from the end of each output stream; defaults to 12000.</param>
    /// <returns>A tool set with command failure tracking.</returns>
    public static LlmToolSet Shell(PathInfo workingDirectory, TimeSpan? timeout = null, int maxOutputCharacters = 12000)
    {
        var execution = new ToolExecution(workingDirectory, timeout, maxOutputCharacters);
        return WithExecution(new ShellTools(execution), execution);
    }

    /// <summary>Creates tools to inspect a local repository and changes since its latest tag, stage paths, commit, and tag.</summary>
    /// <param name="repositoryDirectory">A path inside the repository, resolved when this set is created.</param>
    /// <param name="identity">The commit author and tagger, or null to use the repository configuration.</param>
    /// <param name="maxOutputCharacters">The maximum characters returned for a diff; defaults to 12000.</param>
    /// <returns>A set of local Git tools. Use Only to select individual operations.</returns>
    public static LlmToolSet Git(PathInfo repositoryDirectory, GitIdentity? identity = null, int maxOutputCharacters = 12000)
        => LlmToolSet.From(new GitTools(repositoryDirectory, identity, maxOutputCharacters));

    /// <summary>Creates a tool that reads selected GitHub Actions and Azure Pipelines metadata through the CI helpers.</summary>
    /// <returns>A context tool that excludes credentials and arbitrary environment variables.</returns>
    public static LlmToolSet ContinuousIntegration() => LlmToolSet.From(new ContinuousIntegrationTools());

    /// <summary>Creates tools to read, page, search, create, edit, append, prepend and delete UTF-8 text files.</summary>
    /// <param name="rootDirectory">The root for relative paths. Paths outside it and symbolic links below it are rejected.</param>
    /// <param name="maxOutputCharacters">The maximum returned text per read or search, at least two; defaults to 12000.</param>
    /// <param name="maxFileBytes">The maximum size of each text file read or written; defaults to 4 MiB.</param>
    /// <param name="writablePaths">Optional exact file paths allowed for mutations, relative to rootDirectory or absolute inside it. Null permits all files under the root; an empty collection permits none.</param>
    /// <returns>A file tool set. Use Only with LlmToolNames.Files constants to select operations.</returns>
    public static LlmToolSet Files(PathInfo rootDirectory, int maxOutputCharacters = 12000, int maxFileBytes = 4 * 1024 * 1024,
        IReadOnlyCollection<string>? writablePaths = null)
        => LlmToolSet.From(new FileTools(rootDirectory, maxOutputCharacters, maxFileBytes, writablePaths));

    private static LlmToolSet WithExecution(object tools, ToolExecution execution)
        => new(new Dictionary<string, McpServerTool>(LlmToolSet.From(tools).Tools, StringComparer.Ordinal), [execution]);
}

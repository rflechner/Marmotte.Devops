using System.Reflection;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

/// <summary>A composable selection of MCP tools to pass to Ask.</summary>
/// <remarks>Create a fresh set for each pipeline operation. Combined and filtered sets share command failure state.</remarks>
public sealed class LlmToolSet
{
    internal IReadOnlyDictionary<string, McpServerTool> Tools { get; }
    internal IReadOnlyList<ToolExecution> Executions { get; }

    internal LlmToolSet(Dictionary<string, McpServerTool> tools, IEnumerable<ToolExecution> executions)
    {
        Tools = tools;
        Executions = executions.Distinct().ToArray();
        Names = Array.AsReadOnly(tools.Keys.Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>The names exposed to the model.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Whether any built-in command has failed, timed out, or been canceled since this set was created.</summary>
    public bool HasFailures => Executions.Any(execution => execution.Failure is not null);

    /// <summary>Returns a selection containing only the named tools. Unknown names are rejected.</summary>
    /// <param name="names">The exact MCP tool names to expose.</param>
    /// <returns>A new selection sharing the same tool instances and failure state.</returns>
    public LlmToolSet Only(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Length == 0)
            throw new ArgumentException("Select at least one tool.", nameof(names));
        var selected = new Dictionary<string, McpServerTool>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (!Tools.TryGetValue(name, out var tool))
                throw new ArgumentException($"Unknown tool: '{name}'.", nameof(names));
            if (!selected.TryAdd(name, tool))
                throw new ArgumentException($"Duplicate tool: '{name}'.", nameof(names));
        }
        return new(selected, Executions);
    }

    /// <summary>Throws if a built-in command failed, even if the LLM subsequently returned a diagnosis or a retry succeeded.</summary>
    /// <remarks>Call after displaying the answer to preserve a failed pipeline status. Custom MCP tools retain their own error semantics.</remarks>
    public void ThrowIfFailed()
    {
        var failures = Executions.Select(execution => execution.Failure).Where(failure => failure is not null).ToArray();
        if (failures.Length > 0)
            throw new InvalidOperationException($"LLM pipeline commands failed: {string.Join("; ", failures)}");
    }

    internal static LlmToolSet From(object tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        if (tools is LlmToolSet set)
            return set;
        var type = tools as Type ?? tools.GetType();
        var registered = new Dictionary<string, McpServerTool>(StringComparer.Ordinal);
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (!method.IsDefined(typeof(McpServerToolAttribute), inherit: true))
                continue;
            if (!method.IsStatic && tools is Type)
                throw new ArgumentException("Pass an instance to use non-static MCP tools.", nameof(tools));

            var tool = McpServerTool.Create(method, method.IsStatic ? null : tools);
            var name = tool.ProtocolTool.Name;
            if (name.Length is 0 or > 64 || name.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-')))
                throw new ArgumentException("Tool names must contain 1–64 ASCII letters, digits, underscores or hyphens for Chat Completions.", nameof(tools));
            if (!registered.TryAdd(name, tool))
                throw new ArgumentException($"Duplicate MCP tool name: '{name}'.", nameof(tools));
        }
        if (registered.Count == 0)
            throw new ArgumentException("Supply a class with at least one public method annotated with McpServerTool.", nameof(tools));
        return new(registered, []);
    }
}

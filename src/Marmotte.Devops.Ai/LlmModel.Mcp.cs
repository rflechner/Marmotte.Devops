using System.ClientModel.Primitives;
using System.Reflection;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenAI.Chat;

namespace Marmotte.Devops.Ai;

public sealed partial class LlmModel
{
    /// <summary>Asks a question with local MCP tools and returns the final text answer.</summary>
    /// <param name="prompt">The user message.</param>
    /// <param name="tools">
    /// An instance with public methods annotated with McpServerTool, or a Type for static tools.
    /// Only annotated methods are exposed. The instance remains owned by the caller.
    /// </param>
    /// <param name="systemPrompt">Optional instructions sent before the user message.</param>
    /// <param name="options">
    /// Optional SDK generation settings, copied for this request. Leave Tools empty.
    /// A forced ToolChoice applies to the first model response; subsequent responses use automatic selection.
    /// </param>
    /// <param name="maxToolCalls">Maximum total number of tool invocations. Must be positive; defaults to eight.</param>
    /// <param name="cancellationToken">Cancels model requests, tool calls and the local MCP session.</param>
    /// <returns>The final text answer after any requested tools have completed.</returns>
    /// <remarks>
    /// MCP handles schemas, parameter binding, asynchronous methods and result serialization through an in-process session.
    /// Calls run sequentially. Unknown tools, invalid arguments, tool errors and exceeded limits fail the operation.
    /// </remarks>
    public Task<string> Ask(
        string prompt,
        object tools,
        string? systemPrompt = null,
        ChatCompletionOptions? options = null,
        int maxToolCalls = 8,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (systemPrompt is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(systemPrompt);

        List<ChatMessage> messages = [];
        if (systemPrompt is not null)
            messages.Add(new SystemChatMessage(systemPrompt));
        messages.Add(new UserChatMessage(prompt));
        return Ask(messages, tools, options, maxToolCalls, cancellationToken);
    }

    /// <summary>Continues an explicit conversation with local MCP tools and returns the final text answer.</summary>
    /// <param name="messages">The nonempty conversation history. This method does not append to the supplied sequence.</param>
    /// <param name="tools">An instance with public McpServerTool methods, or a Type for static tools.</param>
    /// <param name="options">SDK generation settings, copied for this request. Leave Tools empty.</param>
    /// <param name="maxToolCalls">Maximum total number of sequential tool invocations. Must be positive.</param>
    /// <param name="cancellationToken">Cancels model requests, tool calls and the local MCP session.</param>
    /// <returns>The final text answer. Tool failures and exceeded limits throw instead of returning a successful answer.</returns>
    public async Task<string> Ask(
        IEnumerable<ChatMessage> messages,
        object tools,
        ChatCompletionOptions? options = null,
        int maxToolCalls = 8,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxToolCalls);
        cancellationToken.ThrowIfCancellationRequested();
        var history = messages.ToList();
        if (history.Count == 0 || history.Any(message => message is null))
            throw new ArgumentException("Supply at least one message, with no null entries.", nameof(messages));
        if (options?.Tools.Count > 0)
            throw new ArgumentException("Leave options.Tools empty when supplying an MCP tool class.", nameof(options));

        var registered = DiscoverTools(tools);
        var requestOptions = options is null ? new ChatCompletionOptions()
            : ModelReaderWriter.Read<ChatCompletionOptions>(ModelReaderWriter.Write(options))!;
        foreach (var tool in registered.Values)
        {
            var definition = tool.ProtocolTool;
            requestOptions.Tools.Add(ChatTool.CreateFunctionTool(definition.Name, definition.Description,
                BinaryData.FromString(definition.InputSchema.GetRawText())));
        }
        requestOptions.AllowParallelToolCalls = false;

        await using var session = await LocalMcpSession.StartAsync(registered.Values, cancellationToken).ConfigureAwait(false);
        var remaining = maxToolCalls;
        var seenCallIds = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var completion = await Complete(history, requestOptions, cancellationToken).ConfigureAwait(false);
            if (completion.ToolCalls.Count == 0)
                return GetText(completion);
            if (!string.IsNullOrEmpty(completion.Refusal) ||
                completion.FinishReason is not (ChatFinishReason.Stop or ChatFinishReason.ToolCalls))
                throw new InvalidOperationException("The model returned an incomplete or refused tool request.");
            if (completion.ToolCalls.Count > remaining)
                throw new InvalidOperationException($"The model exceeded the limit of {maxToolCalls} tool calls.");

            // Validate the entire batch before executing any of its methods.
            var requests = new List<(string Id, CallToolRequestParams Request)>();
            foreach (var call in completion.ToolCalls)
            {
                if (!registered.ContainsKey(call.FunctionName))
                    throw new InvalidOperationException("The model requested a tool that was not supplied to Ask.");
                if (string.IsNullOrWhiteSpace(call.Id) || !seenCallIds.Add(call.Id))
                    throw new InvalidOperationException("Tool call IDs must be nonempty and unique within an Ask operation.");

                using var arguments = JsonDocument.Parse(call.FunctionArguments);
                if (arguments.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidOperationException("Tool arguments must be a JSON object.");
                requests.Add((call.Id, new CallToolRequestParams
                {
                    Name = call.FunctionName,
                    Arguments = arguments.RootElement.EnumerateObject()
                        .ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal),
                }));
            }

            history.Add(new AssistantChatMessage(completion));
            foreach (var (id, request) in requests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await session.Client.CallToolAsync(request, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (result.IsError == true)
                    throw new InvalidOperationException($"MCP tool '{request.Name}' failed. No final answer was requested.");
                if (result.Content.Any(content => content is not TextContentBlock))
                    throw new InvalidOperationException("This text API supports only text and structured MCP tool results.");
                history.Add(new ToolChatMessage(id, JsonSerializer.Serialize(result, McpJsonUtilities.DefaultOptions)));
                remaining--;
            }
            requestOptions.ToolChoice = ChatToolChoice.CreateAutoChoice();
        }
    }

    private static Dictionary<string, McpServerTool> DiscoverTools(object tools)
    {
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
        return registered;
    }
}

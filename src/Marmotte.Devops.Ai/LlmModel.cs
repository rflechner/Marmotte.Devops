using OpenAI.Chat;

namespace Marmotte.Devops.Ai;

/// <summary>Sends text or caller-supplied conversation history to a selected model using Chat Completions.</summary>
/// <remarks>No conversation history is retained between calls. Only the Ask overloads with an explicit tools argument execute tools.</remarks>
public sealed partial class LlmModel
{
    private readonly ChatClient _client;

    internal LlmModel(ChatClient client) => _client = client;

    /// <summary>Asks a question and returns the completed answer as plain text.</summary>
    /// <param name="prompt">The user message, including any context explicitly selected by the caller.</param>
    /// <param name="systemPrompt">Optional instructions sent before the user message.</param>
    /// <param name="options">Optional SDK generation settings, such as the maximum output token count.</param>
    /// <param name="cancellationToken">Cancels the request, including SDK retries.</param>
    /// <returns>The concatenated text parts of the answer.</returns>
    /// <exception cref="InvalidOperationException">
    /// The model refused, did not finish normally, requested tools or returned no text.
    /// Use <see cref="Complete(string, string, ChatCompletionOptions, CancellationToken)"/> to inspect these responses directly.
    /// </exception>
    public async Task<string> Ask(
        string prompt,
        string? systemPrompt = null,
        ChatCompletionOptions? options = null,
        CancellationToken cancellationToken = default)
        => GetText(await Complete(prompt, systemPrompt, options, cancellationToken).ConfigureAwait(false));

    /// <summary>Returns a completed text answer for an explicit conversation, including tool results.</summary>
    /// <param name="messages">The nonempty conversation history to send, in order. The caller owns the history.</param>
    /// <param name="options">Optional SDK generation settings. Use a separate instance for concurrent calls.</param>
    /// <param name="cancellationToken">Cancels the request, including SDK retries.</param>
    /// <returns>The concatenated text parts of the answer. No message is appended to the supplied history.</returns>
    /// <exception cref="InvalidOperationException">
    /// The model refused, did not finish normally, requested tools or returned no text.
    /// Use <see cref="Complete(IEnumerable{ChatMessage}, ChatCompletionOptions, CancellationToken)"/> to inspect these responses directly.
    /// </exception>
    public async Task<string> Ask(
        IEnumerable<ChatMessage> messages,
        ChatCompletionOptions? options = null,
        CancellationToken cancellationToken = default)
        => GetText(await Complete(messages, options, cancellationToken).ConfigureAwait(false));

    /// <summary>Returns the SDK response, including text, token usage, refusal and finish reason.</summary>
    /// <param name="prompt">The user message. Each call starts a new, independent request.</param>
    /// <param name="systemPrompt">Optional instructions sent before the user message.</param>
    /// <param name="options">Optional SDK generation settings. Use a separate instance for concurrent calls.</param>
    /// <param name="cancellationToken">Cancels the request, including SDK retries.</param>
    /// <returns>The complete SDK response. Tool calls are returned as data and are never executed.</returns>
    /// <remarks>SDK errors and cancellation propagate to the caller.</remarks>
    public async Task<ChatCompletion> Complete(
        string prompt,
        string? systemPrompt = null,
        ChatCompletionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (systemPrompt is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(systemPrompt);
        cancellationToken.ThrowIfCancellationRequested();

        List<ChatMessage> messages = [];
        if (systemPrompt is not null)
            messages.Add(new SystemChatMessage(systemPrompt));
        messages.Add(new UserChatMessage(prompt));

        return await Complete(messages, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the SDK response for an explicit conversation, including assistant tool calls and tool results.</summary>
    /// <param name="messages">
    /// The nonempty conversation history to send, in order. Include the assistant's tool calls followed by a
    /// <see cref="ToolChatMessage"/> for each result, with its matching tool call ID, to continue after a tool call.
    /// </param>
    /// <param name="options">Optional SDK generation settings, including tool definitions and tool choice.</param>
    /// <param name="cancellationToken">Cancels the request, including SDK retries.</param>
    /// <returns>The complete SDK response. The caller decides which tools to execute and which messages to retain.</returns>
    /// <remarks>The supplied sequence is copied before sending. No history is retained or appended by this client.</remarks>
    public async Task<ChatCompletion> Complete(
        IEnumerable<ChatMessage> messages,
        ChatCompletionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        cancellationToken.ThrowIfCancellationRequested();
        var history = messages.ToArray();
        if (history.Length == 0 || history.Any(message => message is null))
            throw new ArgumentException("Supply at least one message, with no null entries.", nameof(messages));

        return await _client.CompleteChatAsync(history, options, cancellationToken).ConfigureAwait(false);
    }

    private static string GetText(ChatCompletion completion)
    {
        if (!string.IsNullOrEmpty(completion.Refusal))
            throw new InvalidOperationException("The model refused to answer. Use Complete to inspect the response.");

        if (completion.FinishReason != ChatFinishReason.Stop || completion.ToolCalls.Count > 0)
            throw new InvalidOperationException($"The model did not return a complete text answer (finish reason: {completion.FinishReason}). Use Complete to inspect the response.");

        var text = string.Concat(completion.Content.Select(part => part.Text));
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("The model returned no text. Use Complete to inspect the response.");

        return text;
    }
}

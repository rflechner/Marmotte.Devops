using OpenAI.Chat;

namespace Marmotte.Devops.Ai;

/// <summary>Sends independent text requests to a selected model using Chat Completions.</summary>
/// <remarks>No prompt, response or conversation history is retained between calls.</remarks>
public sealed class LlmModel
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
    /// Use <see cref="Complete"/> to inspect these responses directly.
    /// </exception>
    public async Task<string> Ask(
        string prompt,
        string? systemPrompt = null,
        ChatCompletionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var completion = await Complete(prompt, systemPrompt, options, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(completion.Refusal))
            throw new InvalidOperationException("The model refused to answer. Use Complete to inspect the response.");

        if (completion.FinishReason != ChatFinishReason.Stop || completion.ToolCalls.Count > 0)
            throw new InvalidOperationException($"The model did not return a complete text answer (finish reason: {completion.FinishReason}). Use Complete to inspect the response.");

        var text = string.Concat(completion.Content.Select(part => part.Text));
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("The model returned no text. Use Complete to inspect the response.");

        return text;
    }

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

        return await _client.CompleteChatAsync(messages, options, cancellationToken).ConfigureAwait(false);
    }
}

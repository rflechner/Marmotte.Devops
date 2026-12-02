using OpenAI;

namespace Marmotte.Devops.Ai;

/// <summary>A reusable OpenAI client with explicit model selection and no conversation state.</summary>
public sealed class LlmConnection
{
    private readonly OpenAIClient _client;

    internal LlmConnection(OpenAIClient client) => _client = client;

    /// <summary>Selects a model without making a network request.</summary>
    /// <param name="name">The model identifier supported by the configured endpoint.</param>
    /// <returns>A reusable model client. Selecting another model does not change existing clients.</returns>
    public LlmModel Model(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new LlmModel(_client.GetChatClient(name));
    }
}

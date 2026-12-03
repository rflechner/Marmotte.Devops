using System.ClientModel;
using OpenAI;

namespace Marmotte.Devops.Ai;

/// <summary>Connects build scripts to OpenAI or an OpenAI-compatible Chat Completions endpoint.</summary>
public static class Llm
{
    /// <summary>Creates a reusable client without making a network request.</summary>
    /// <param name="url">
    /// The absolute HTTP or HTTPS API base URL, including its API prefix, such as
    /// <c>https://api.openai.com/v1</c>, or the full <c>/chat/completions</c> URL.
    /// </param>
    /// <param name="token">The API key. Read it from a secret or environment variable.</param>
    /// <param name="configure">
    /// Optional SDK client configuration, such as network timeout, retries or transport.
    /// The explicit <paramref name="url"/> takes precedence over the configured endpoint.
    /// </param>
    /// <returns>A connection from which to select one or more models.</returns>
    public static LlmConnection Connect(string url, string token, Action<OpenAIClientOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(endpoint.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Query) ||
            !string.IsNullOrEmpty(endpoint.Fragment))
        {
            throw new ArgumentException("Use an absolute HTTP or HTTPS API URL without credentials, a query or a fragment.", nameof(url));
        }

        const string completionsPath = "/chat/completions";
        var path = endpoint.AbsolutePath.TrimEnd('/');
        if (path.EndsWith(completionsPath, StringComparison.Ordinal))
            endpoint = new UriBuilder(endpoint) { Path = path[..^completionsPath.Length] + "/" }.Uri;

        var options = new OpenAIClientOptions();
        configure?.Invoke(options);
        options.Endpoint = endpoint;

        return new LlmConnection(new OpenAIClient(new ApiKeyCredential(token), options));
    }
}

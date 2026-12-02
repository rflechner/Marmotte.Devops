using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using OpenAI.Chat;
using Xunit;

namespace Marmotte.Devops.Ai.Tests;

public class LlmTests
{
    [Theory]
    [InlineData("http://localhost:8888/v1")]
    [InlineData("http://localhost:8888/v1/")]
    [InlineData("http://localhost:8888/v1/chat/completions")]
    [InlineData("http://localhost:8888/v1/chat/completions/")]
    public async Task Ask_uses_the_endpoint_token_model_and_generation_options(string url)
    {
        using var endpoint = new StubEndpoint(url);
        var model = endpoint.Connection.Model("unsloth/Inkling-2-Mini-GGUF:UD-Q2_K_XL");
        Assert.Empty(endpoint.Handler.Requests);

        var answer = await model.Ask("Explain this failure.", systemPrompt: "Be concise.",
            options: new ChatCompletionOptions { MaxOutputTokenCount = 128 },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("An explanation.", answer);
        var request = Assert.Single(endpoint.Handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://localhost:8888/v1/chat/completions", request.Url);
        Assert.Equal("Bearer test-token", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("unsloth/Inkling-2-Mini-GGUF:UD-Q2_K_XL", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(128, body.RootElement.GetProperty("max_completion_tokens").GetInt32());
        var messages = body.RootElement.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("Be concise.", messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("Explain this failure.", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Models_and_requests_do_not_share_conversation_state()
    {
        using var endpoint = new StubEndpoint();
        var first = endpoint.Connection.Model("first");
        var second = endpoint.Connection.Model("second");

        await first.Ask("First question", systemPrompt: "First instructions", cancellationToken: TestContext.Current.CancellationToken);
        await second.Ask("Second question", cancellationToken: TestContext.Current.CancellationToken);
        await first.Ask("Third question", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, endpoint.Handler.Requests.Count);
        var expectedModels = new[] { "first", "second", "first" };
        for (var i = 0; i < expectedModels.Length; i++)
        {
            using var body = JsonDocument.Parse(endpoint.Handler.Requests[i].Body);
            Assert.Equal(expectedModels[i], body.RootElement.GetProperty("model").GetString());
            var messages = body.RootElement.GetProperty("messages");
            Assert.Equal(i == 0 ? 2 : 1, messages.GetArrayLength());
        }
        Assert.DoesNotContain("First question", endpoint.Handler.Requests[2].Body);
        Assert.DoesNotContain("First instructions", endpoint.Handler.Requests[2].Body);
    }

    [Fact]
    public async Task Ask_joins_all_text_parts()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = Completion(new[]
        {
            new { type = "text", text = "First " },
            new { type = "text", text = "second." }
        });

        Assert.Equal("First second.", await endpoint.Connection.Model("test").Ask("Explain.", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("length", "Partial answer", null)]
    [InlineData("content_filter", "Partial answer", null)]
    [InlineData("stop", null, "Cannot answer")]
    [InlineData("stop", "", null)]
    public async Task Ask_does_not_present_incomplete_or_refused_answers_as_success(string reason, string? content, string? refusal)
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = Completion(content, reason, refusal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Connection.Model("test").Ask("Explain.", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Tool_calls_are_never_executed_or_treated_as_a_text_answer()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = Completion("Some text", toolCalls: [new
        {
            id = "call_1", type = "function", function = new { name = "run_command", arguments = "{}" }
        }]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Connection.Model("test").Ask("Explain.", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(endpoint.Handler.Requests);
    }

    [Fact]
    public async Task Complete_preserves_metadata_and_partial_text()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = Completion("Partial answer", "length");

        var response = await endpoint.Connection.Model("test").Complete("Explain.", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ChatFinishReason.Length, response.FinishReason);
        Assert.Equal("Partial answer", Assert.Single(response.Content).Text);
        Assert.Equal(10, response.Usage.InputTokenCount);
        Assert.Equal(5, response.Usage.OutputTokenCount);
    }

    [Fact]
    public async Task Api_errors_are_preserved()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Status = HttpStatusCode.Unauthorized;
        endpoint.Handler.Response = """{"error":{"message":"Invalid token","type":"authentication_error","code":"invalid_api_key"}}""";

        var exception = await Assert.ThrowsAsync<ClientResultException>(() => endpoint.Connection.Model("test").Ask("Explain.", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(401, exception.Status);
        Assert.Single(endpoint.Handler.Requests);
    }

    [Fact]
    public async Task Cancellation_reaches_an_in_flight_request()
    {
        using var endpoint = new StubEndpoint();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        endpoint.Handler.WaitForCancellation = true;

        var request = endpoint.Connection.Model("test").Ask("Explain.", cancellationToken: cancellation.Token);
        await endpoint.Handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Single(endpoint.Handler.Requests);
    }

    [Fact]
    public async Task Already_canceled_requests_do_not_reach_the_endpoint()
    {
        using var endpoint = new StubEndpoint();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => endpoint.Connection.Model("test")
            .Ask("Explain.", cancellationToken: new CancellationToken(canceled: true)));
        Assert.Empty(endpoint.Handler.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("/v1")]
    [InlineData("file:///tmp/api")]
    [InlineData("https://user:password@example.com/v1")]
    [InlineData("https://example.com/v1?token=secret")]
    [InlineData("https://example.com/v1#fragment")]
    public void Invalid_endpoints_are_rejected_without_echoing_credentials(string url)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() => Llm.Connect(url, "test-token"));
        Assert.Equal("url", exception.ParamName);
        Assert.DoesNotContain("secret", exception.Message);
        Assert.DoesNotContain("password", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Missing_tokens_models_and_prompts_are_rejected(string? value)
    {
        Assert.ThrowsAny<ArgumentException>(() => Llm.Connect("http://localhost/v1", value!));
        using var endpoint = new StubEndpoint();
        Assert.ThrowsAny<ArgumentException>(() => endpoint.Connection.Model(value!));
        var model = endpoint.Connection.Model("test");
        await Assert.ThrowsAnyAsync<ArgumentException>(() => model.Ask(value!, cancellationToken: TestContext.Current.CancellationToken));
        if (value is not null)
            await Assert.ThrowsAnyAsync<ArgumentException>(() => model.Ask("Explain.", systemPrompt: value, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(endpoint.Handler.Requests);
    }

    private static string Completion(object? content, string finishReason = "stop", string? refusal = null, object[]? toolCalls = null)
        => JsonSerializer.Serialize(new
        {
            id = "chatcmpl-test", @object = "chat.completion", created = 1700000000, model = "test",
            choices = new[] { new { index = 0, finish_reason = finishReason, message = new { role = "assistant", content, refusal, tool_calls = toolCalls } } },
            usage = new { prompt_tokens = 10, completion_tokens = 5, total_tokens = 15 }
        });

    private sealed class StubEndpoint : IDisposable
    {
        private readonly HttpClient _http;
        internal RecordingHandler Handler { get; } = new();
        internal LlmConnection Connection { get; }

        internal StubEndpoint(string url = "http://localhost:8888/v1")
        {
            _http = new HttpClient(Handler);
            Connection = Llm.Connect(url, "test-token", options =>
            {
                options.Transport = new HttpClientPipelineTransport(_http);
                options.RetryPolicy = new ClientRetryPolicy(0);
                options.Endpoint = new Uri("https://ignored.example/v1");
            });
        }

        public void Dispose() => _http.Dispose();
    }

    private sealed record RecordedRequest(HttpMethod Method, string Url, string? Authorization, string Body);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        internal List<RecordedRequest> Requests { get; } = [];
        internal string Response { get; set; } = Completion("An explanation.");
        internal HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        internal bool WaitForCancellation { get; set; }
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new(request.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(),
                await request.Content!.ReadAsStringAsync(cancellationToken)));
            Started.TrySetResult();
            if (WaitForCancellation)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return new HttpResponseMessage(Status) { Content = new StringContent(Response, Encoding.UTF8, "application/json") };
        }
    }
}

using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenAI.Chat;
using Xunit;

namespace Marmotte.Devops.Ai.Tests;

public partial class LlmTests
{
    [Fact]
    public async Task Ask_uses_Mcp_schemas_typed_defaults_async_results_and_request_context()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Responses.Enqueue(ToolCompletion("add_numbers", """{"left":5}""", "call_add"));
        endpoint.Handler.Responses.Enqueue(ToolCompletion("get_context", "{}", "call_context"));
        endpoint.Handler.Responses.Enqueue(Completion("The sum is 10."));
        var tools = new ArithmeticTools(3);
        var toolChoice = ChatToolChoice.CreateFunctionChoice("add_numbers");
        var options = new ChatCompletionOptions
        {
            MaxOutputTokenCount = 128,
            ToolChoice = toolChoice,
        };

        var answer = await endpoint.Connection.Model("test").Ask("Calculate the sum.", tools: tools,
            options: options, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("The sum is 10.", answer);
        Assert.Equal(1, tools.Calls);
        Assert.True(tools.ReceivedCancellation);
        Assert.True(tools.ReceivedContext);
        Assert.False(tools.Disposed);
        Assert.Empty(options.Tools);
        Assert.Same(toolChoice, options.ToolChoice);
        Assert.Equal(3, endpoint.Handler.Requests.Count);
        using var first = JsonDocument.Parse(endpoint.Handler.Requests[0].Body);
        var definitions = first.RootElement.GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(2, definitions.Length);
        var function = definitions.Single(item => item.GetProperty("function").GetProperty("name").GetString() == "add_numbers").GetProperty("function");
        Assert.Equal("Add two integers and the configured offset.", function.GetProperty("description").GetString());
        var schema = function.GetProperty("parameters");
        Assert.Equal("integer", schema.GetProperty("properties").GetProperty("left").GetProperty("type").GetString());
        Assert.Equal("The first integer.", schema.GetProperty("properties").GetProperty("left").GetProperty("description").GetString());
        Assert.False(schema.GetProperty("properties").TryGetProperty("cancellationToken", out _));
        Assert.Equal(new[] { "left" }, schema.GetProperty("required").EnumerateArray().Select(value => value.GetString()));

        using var second = JsonDocument.Parse(endpoint.Handler.Requests[1].Body);
        Assert.Equal("auto", second.RootElement.GetProperty("tool_choice").GetString());
        Assert.Equal(128, second.RootElement.GetProperty("max_completion_tokens").GetInt32());
        var messages = second.RootElement.GetProperty("messages");
        Assert.Equal("call_add", messages[1].GetProperty("tool_calls")[0].GetProperty("id").GetString());
        Assert.Equal("call_add", messages[2].GetProperty("tool_call_id").GetString());
        using var toolResult = JsonDocument.Parse(messages[2].GetProperty("content").GetString()!);
        Assert.Equal(10, toolResult.RootElement.GetProperty("structuredContent").GetProperty("sum").GetInt32());
        using var third = JsonDocument.Parse(endpoint.Handler.Requests[2].Body);
        Assert.Equal("call_context", third.RootElement.GetProperty("messages")[4].GetProperty("tool_call_id").GetString());
    }

    [Fact]
    public async Task Ask_accepts_a_static_tool_type_and_does_not_mutate_explicit_history()
    {
        using var endpoint = new StubEndpoint();
        // Some endpoints return stop for a forced function choice.
        endpoint.Handler.Responses.Enqueue(ToolCompletion("echo", """{"text":"hello"}""", "call_echo", "stop"));
        endpoint.Handler.Responses.Enqueue(Completion("hello"));
        List<ChatMessage> history = [new UserChatMessage("Echo hello.")];

        var answer = await endpoint.Connection.Model("test").Ask(history, tools: typeof(StaticTools),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("hello", answer);
        Assert.Single(history);
        using var request = JsonDocument.Parse(endpoint.Handler.Requests[1].Body);
        using var result = JsonDocument.Parse(request.RootElement.GetProperty("messages")[2].GetProperty("content").GetString()!);
        Assert.Equal("hello", result.RootElement.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Unknown_tools_in_a_batch_are_rejected_before_any_method_runs()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = Completion(null, "tool_calls", toolCalls:
        [
            new { id = "call_a", type = "function", function = new { name = "add_numbers", arguments = """{"left":5}""" } },
            new { id = "call_b", type = "function", function = new { name = "unannotated", arguments = "{}" } },
        ]);
        var tools = new ArithmeticTools(0);

        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Connection.Model("test").Ask("Do something.", tools: tools,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(0, tools.Calls);
        Assert.Single(endpoint.Handler.Requests);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"left\":\"invalid integer\"}")]
    [InlineData("[]")]
    public async Task Invalid_tool_arguments_do_not_invoke_the_method(string arguments)
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = ToolCompletion("add_numbers", arguments);
        var tools = new ArithmeticTools(0);

        await Assert.ThrowsAnyAsync<Exception>(() => endpoint.Connection.Model("test").Ask("Add.", tools: tools,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(0, tools.Calls);
        Assert.Single(endpoint.Handler.Requests);
    }

    [Theory]
    [InlineData("throw_error")]
    [InlineData("return_error")]
    public async Task Tool_failures_stop_Ask_without_exposing_exception_details_to_the_model(string name)
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = ToolCompletion(name, "{}");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Connection.Model("test")
            .Ask("Run.", tools: new ErrorTools(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains(name, exception.Message);
        Assert.DoesNotContain("private details", exception.Message);
        Assert.Single(endpoint.Handler.Requests);
    }

    [Fact]
    public async Task Call_limit_stops_repeated_model_requests_before_an_extra_invocation()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Responses.Enqueue(ToolCompletion("add_numbers", """{"left":1}""", "call_1"));
        endpoint.Handler.Responses.Enqueue(ToolCompletion("add_numbers", """{"left":2}""", "call_2"));
        var tools = new ArithmeticTools(0);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Connection.Model("test")
            .Ask("Keep adding.", tools: tools, maxToolCalls: 1, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("limit of 1", exception.Message);
        Assert.Equal(1, tools.Calls);
        Assert.Equal(2, endpoint.Handler.Requests.Count);
    }

    [Fact]
    public async Task Cancellation_reaches_a_running_Mcp_tool_and_closes_the_session()
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = ToolCompletion("wait", "{}");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var tools = new WaitingTools();

        var request = endpoint.Connection.Model("test").Ask("Wait.", tools: tools, cancellationToken: cancellation.Token);
        await tools.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        await tools.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Single(endpoint.Handler.Requests);
    }

    [Fact]
    public async Task Invalid_tool_registration_is_rejected_before_contacting_the_model()
    {
        using var endpoint = new StubEndpoint();
        var model = endpoint.Connection.Model("test");
        var cancellation = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentException>(() => model.Ask("Run.", tools: new object(), cancellationToken: cancellation));
        await Assert.ThrowsAsync<ArgumentException>(() => model.Ask("Run.", tools: typeof(ArithmeticTools), cancellationToken: cancellation));
        await Assert.ThrowsAsync<ArgumentException>(() => model.Ask("Run.", tools: new DuplicateTools(), cancellationToken: cancellation));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => model.Ask("Run.", tools: typeof(StaticTools), maxToolCalls: 0, cancellationToken: cancellation));
        Assert.Empty(endpoint.Handler.Requests);
    }

    private static string ToolCompletion(string name, string arguments, string id = "call_1", string reason = "tool_calls")
        => Completion(null, reason, toolCalls: [new { id, type = "function", function = new { name, arguments } }]);

    [McpServerToolType]
    private sealed class ArithmeticTools(int offset) : IDisposable
    {
        internal int Calls { get; private set; }
        internal bool ReceivedCancellation { get; private set; }
        internal bool ReceivedContext { get; private set; }
        internal bool Disposed { get; private set; }

        [McpServerTool(Name = "add_numbers", UseStructuredContent = true, ReadOnly = true)]
        [Description("Add two integers and the configured offset.")]
        public async ValueTask<SumResult> Add([Description("The first integer.")] int left, int right = 2, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            ReceivedCancellation = cancellationToken.CanBeCanceled;
            Calls++;
            return new(left + right + offset);
        }

        [McpServerTool(Name = "get_context")]
        public string Context(RequestContext<CallToolRequestParams> request)
        {
            ReceivedContext = request.Params.Name == "get_context";
            return request.Params.Name;
        }

        public void Unannotated() => throw new InvalidOperationException("Must not be exposed.");
        public void Dispose() => Disposed = true;
    }

    private sealed record SumResult(int Sum);

    [McpServerToolType]
    private static class StaticTools
    {
        [McpServerTool(Name = "echo")]
        public static string Echo(string text) => text;
    }

    [McpServerToolType]
    private sealed class ErrorTools
    {
        [McpServerTool(Name = "throw_error")]
        public string ThrowError() => throw new InvalidOperationException("private details");

        [McpServerTool(Name = "return_error")]
        public CallToolResult ReturnError() => new() { IsError = true, Content = [new TextContentBlock { Text = "error" }] };
    }

    [McpServerToolType]
    private sealed class WaitingTools
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        [McpServerTool(Name = "wait")]
        public async Task<string> Wait(CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            finally { Stopped.TrySetResult(); }
            return "done";
        }
    }

    [McpServerToolType]
    private sealed class DuplicateTools
    {
        [McpServerTool(Name = "duplicate")]
        public string First() => "first";

        [McpServerTool(Name = "duplicate")]
        public string Second() => "second";
    }
}

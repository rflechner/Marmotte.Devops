using System.Diagnostics;
using System.Text.Json;
using LibGit2Sharp;
using Marmotte.Devops.VersionControl;
using Xunit;

namespace Marmotte.Devops.Ai.Tests;

[CollectionDefinition(DisableParallelization = true)]
public sealed class BuiltInEnvironmentCollection;

[Collection<BuiltInEnvironmentCollection>]
public partial class LlmTests
{
    [Fact]
    public async Task Built_in_sets_combine_with_custom_classes_and_expose_only_selected_tools()
    {
        using var directory = new ToolDirectory();
        var tools = LlmTools.Combine(
            LlmTools.Dotnet(directory.Path).Only("dotnet_execute"),
            LlmTools.Shell(directory.Path),
            LlmTools.Git(directory.Path).Only("git_status", "git_diff"),
            LlmTools.ContinuousIntegration(), typeof(StaticTools));
        Assert.Equal(new[] { "ci_get_context", "dotnet_execute", "echo", "git_diff", "git_status", "shell_execute" }, tools.Names);
        Assert.False(tools.HasFailures);
        tools.ThrowIfFailed();
        Assert.Throws<ArgumentException>(() => tools.Only("git_commit"));
        Assert.Throws<ArgumentException>(() => tools.Only());
        Assert.Throws<ArgumentException>(() => LlmTools.Combine(tools, typeof(StaticTools)));
        Assert.Throws<ArgumentException>(() => LlmTools.Combine());

        using var endpoint = new StubEndpoint();
        endpoint.Handler.Responses.Enqueue(ToolCompletion("echo", """{"text":"combined"}"""));
        endpoint.Handler.Responses.Enqueue(Completion("combined"));
        Assert.Equal("combined", await endpoint.Connection.Model("test").Ask("Echo.", tools: tools,
            cancellationToken: TestContext.Current.CancellationToken));
        using var request = JsonDocument.Parse(endpoint.Handler.Requests[0].Body);
        var definitions = request.RootElement.GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(tools.Names, definitions.Select(item => item.GetProperty("function").GetProperty("name").GetString()).Order());
        Assert.False(request.RootElement.TryGetProperty("tool_choice", out _));
        foreach (var definition in definitions)
            Assert.False(definition.GetProperty("function").GetProperty("parameters").GetProperty("properties").TryGetProperty("cancellationToken", out _));

        endpoint.Handler.Response = ToolCompletion("git_commit", """{"message":"must not run"}""", "call_forbidden");
        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Connection.Model("test").Ask("Run.", tools: tools,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Shell_preserves_arguments_working_directory_output_and_failure_after_a_successful_retry()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses the Unix sh executable.");
        using var directory = new ToolDirectory();
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "marker.txt"), "from workspace:");
        var shell = LlmTools.Shell(directory.Path, maxOutputCharacters: 20);
        var tools = LlmTools.Combine(shell, typeof(StaticTools)).Only("shell_execute", "echo");
        var literal = "spaces; $(echo should-not-run)";
        var failed = await InvokeBuiltInAsync(tools, "shell_execute", new
        {
            command = "sh", arguments = new[] { "-c", "cat marker.txt; printf '%s' \"$1\"; printf 'error details' >&2; exit 7", "sample", literal },
        });
        Assert.False(failed.GetProperty("succeeded").GetBoolean());
        Assert.Equal(7, failed.GetProperty("exitCode").GetInt32());
        Assert.Equal(literal[^20..], failed.GetProperty("standardOutput").GetString());
        Assert.Equal("error details", failed.GetProperty("errorOutput").GetString());
        Assert.True(failed.GetProperty("outputTruncated").GetBoolean());
        var retry = await InvokeBuiltInAsync(tools, "shell_execute", new { command = "sh", arguments = new[] { "-c", "cat marker.txt" } });
        Assert.True(retry.GetProperty("succeeded").GetBoolean());
        Assert.Equal("from workspace:", retry.GetProperty("standardOutput").GetString());
        Assert.True(tools.HasFailures);
        Assert.True(shell.HasFailures);
        Assert.Contains("exit code 7", Assert.Throws<InvalidOperationException>(() => tools.ThrowIfFailed()).Message);
        Assert.Throws<InvalidOperationException>(() => shell.ThrowIfFailed());
    }

    [Fact]
    public async Task Missing_executables_are_returned_for_diagnosis_and_fail_the_pipeline_check()
    {
        using var directory = new ToolDirectory();
        var tools = LlmTools.Shell(directory.Path);
        var result = await InvokeBuiltInAsync(tools, "shell_execute", new { command = "marmotte-nonexistent-executable" });
        Assert.False(result.GetProperty("started").GetBoolean());
        Assert.False(result.GetProperty("succeeded").GetBoolean());
        Assert.False(result.TryGetProperty("exitCode", out _));
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("startError").GetString()));
        Assert.Throws<InvalidOperationException>(() => tools.ThrowIfFailed());
    }

    [Fact]
    public async Task Command_timeout_returns_a_failure_and_stops_waiting_for_the_process()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses the Unix sleep executable.");
        using var directory = new ToolDirectory();
        var tools = LlmTools.Shell(directory.Path, timeout: TimeSpan.FromMilliseconds(150));
        var stopwatch = Stopwatch.StartNew();
        var result = await InvokeBuiltInAsync(tools, "shell_execute", new { command = "sleep", arguments = new[] { "30" } });
        Assert.True(result.GetProperty("timedOut").GetBoolean());
        Assert.False(result.GetProperty("succeeded").GetBoolean());
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10));
        Assert.Throws<InvalidOperationException>(() => tools.ThrowIfFailed());
    }

    [Fact]
    public async Task Caller_cancellation_interrupts_a_running_builtin_instead_of_requesting_a_diagnosis()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses the Unix sh executable.");
        using var directory = new ToolDirectory();
        var tools = LlmTools.Shell(directory.Path);
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = ToolCompletion("shell_execute", JsonSerializer.Serialize(new
        {
            command = "sh", arguments = new[] { "-c", "touch started; sleep 30" },
        }));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var task = endpoint.Connection.Model("test").Ask("Wait.", tools: tools, cancellationToken: cancellation.Token);
        var marker = System.IO.Path.Combine(directory.Path, "started");
        try
        {
            using var startedTimeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            startedTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            while (!File.Exists(marker))
                await Task.Delay(20, startedTimeout.Token);
        }
        finally { cancellation.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Single(endpoint.Handler.Requests);
    }

    [Fact]
    public async Task Dotnet_uses_the_real_helper_and_returns_compilation_errors_to_the_model()
    {
        using var directory = new ToolDirectory();
        var tools = LlmTools.Dotnet(directory.Path);
        var info = await InvokeBuiltInAsync(tools, "dotnet_execute", new { command = "--version" });
        Assert.True(info.GetProperty("succeeded").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(info.GetProperty("standardOutput").GetString()));
        var result = await InvokeBuiltInAsync(tools, "dotnet_build", new { project = "missing project.csproj", noRestore = true });
        Assert.False(result.GetProperty("succeeded").GetBoolean());
        Assert.NotEqual(0, result.GetProperty("exitCode").GetInt32());
        Assert.Contains("missing project.csproj", result.GetProperty("standardOutput").GetString());
        Assert.Throws<InvalidOperationException>(() => tools.ThrowIfFailed());
    }

    [Fact]
    public async Task Git_tools_inspect_stage_commit_and_tag_an_isolated_repository()
    {
        using var directory = new ToolDirectory();
        Repository.Init(directory.Path);
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "sample.txt"), "first\n");
        var tools = LlmTools.Git(directory.Path, new GitIdentity("Tool Test", "test@example.com"));
        var initial = await InvokeBuiltInAsync(tools, "git_status", new { });
        Assert.False(initial.TryGetProperty("head", out _));
        Assert.Equal("sample.txt", initial.GetProperty("changes")[0].GetProperty("path").GetString());
        await InvokeBuiltInAsync(tools, "git_stage", new { paths = new[] { "sample.txt" } }, structured: false);
        var staged = await InvokeBuiltInAsync(tools, "git_diff", new { staged = true });
        Assert.Contains("+first", staged.GetProperty("patch").GetString());
        var commit = await InvokeBuiltInAsync(tools, "git_commit", new { message = "test: first" });
        Assert.Equal("Tool Test", commit.GetProperty("authorName").GetString());
        var tag = await InvokeBuiltInAsync(tools, "git_create_tag", new { name = "v0-test", message = "A test tag" });
        Assert.Equal(commit.GetProperty("sha").GetString(), tag.GetProperty("sha").GetString());
        var clean = await InvokeBuiltInAsync(tools, "git_status", new { });
        Assert.False(clean.GetProperty("isDirty").GetBoolean());
        File.AppendAllText(System.IO.Path.Combine(directory.Path, "sample.txt"), "second\n");
        var diff = await InvokeBuiltInAsync(tools, "git_diff", new { });
        Assert.Contains("+second", diff.GetProperty("patch").GetString());
        var history = await InvokeBuiltInAsync(tools, "git_log", new { count = 1 });
        Assert.Contains("test: first", history.ToString());
        using var git = Git.Open(directory.Path);
        Assert.Equal("test: first", git.Head.MessageShort);
        Assert.Single(git.Tags);
    }

    [Theory]
    [InlineData("github_actions")]
    [InlineData("azure_pipelines")]
    [InlineData("local")]
    public async Task Ci_context_reads_selected_helper_metadata_without_tokens(string provider)
    {
        var variables = new Dictionary<string, string?>
        {
            ["GITHUB_ACTIONS"] = (provider == "github_actions").ToString(),
            ["TF_BUILD"] = (provider == "azure_pipelines").ToString(),
            ["GITHUB_RUN_ID"] = "123", ["BUILD_BUILDID"] = "456",
            ["GITHUB_TOKEN"] = "never-send-github-token", ["SYSTEM_ACCESSTOKEN"] = "never-send-azure-token",
            ["MARMOTTE_DEVOPS_IA_TOKEN"] = "never-send-model-token",
            ["GITHUB_HEAD_REF"] = "feature/tools", ["SYSTEM_PULLREQUEST_SOURCEBRANCH"] = "refs/heads/tools",
        };
        var previous = variables.Keys.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (name, value) in variables)
                Environment.SetEnvironmentVariable(name, value);
            var result = await InvokeBuiltInAsync(LlmTools.ContinuousIntegration(), "ci_get_context", new { });
            Assert.Equal(provider, result.GetProperty("provider").GetString());
            Assert.DoesNotContain("never-send", result.ToString());
            if (provider != "local")
            {
                Assert.Equal(provider == "github_actions" ? "123" : "456", result.GetProperty("runId").GetString());
                Assert.Equal(provider == "github_actions" ? "feature/tools" : "refs/heads/tools", result.GetProperty("sourceBranch").GetString());
            }
            else Assert.Single(result.EnumerateObject());
        }
        finally
        {
            foreach (var (name, value) in previous)
                Environment.SetEnvironmentVariable(name, value);
        }
    }

    [Fact]
    public void Invalid_builtin_configuration_is_rejected_before_an_operation()
    {
        using var directory = new ToolDirectory();
        Assert.Throws<ArgumentOutOfRangeException>(() => LlmTools.Dotnet(directory.Path, timeout: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => LlmTools.Shell(directory.Path, maxOutputCharacters: 0));
        Assert.Throws<ArgumentException>(() => LlmTools.Shell(System.IO.Path.Combine(directory.Path, "absent")));
    }

    private static async Task<JsonElement> InvokeBuiltInAsync(LlmToolSet tools, string name, object arguments, bool structured = true)
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Responses.Enqueue(ToolCompletion(name, JsonSerializer.Serialize(arguments)));
        endpoint.Handler.Responses.Enqueue(Completion("Operation inspected."));
        Assert.Equal("Operation inspected.", await endpoint.Connection.Model("test").Ask("Run the selected operation.", tools: tools,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(2, endpoint.Handler.Requests.Count);
        using var request = JsonDocument.Parse(endpoint.Handler.Requests[1].Body);
        var message = request.RootElement.GetProperty("messages").EnumerateArray().Single(item => item.GetProperty("role").GetString() == "tool");
        using var result = JsonDocument.Parse(message.GetProperty("content").GetString()!);
        return (structured ? result.RootElement.GetProperty("structuredContent") : result.RootElement.GetProperty("content")).Clone();
    }

    private sealed class ToolDirectory : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "marmotte tools " + Guid.NewGuid().ToString("N"));
        internal ToolDirectory() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Path, recursive: true);
        }
    }
}

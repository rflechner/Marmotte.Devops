# LLM calls with Unsloth Desktop

This sample uses the local Marmotte.Devops.Ai project and the official OpenAI
SDK to explain a fictional test failure, either directly or through a function
call. `InspectPipeline` and `ReleaseNotes` use built-in tools to inspect the actual
execution context and repository; the other targets use predefined failure data.

Start Unsloth Desktop with the model
`Ministral-3-3B-Instruct-2512-GGUF:Q4_K_M` and its Chat Completions endpoint at
`http://127.0.0.1:8888/v1/chat/completions`.

Set `MARMOTTE_DEVOPS_IA_TOKEN` to your server token in the environment of the process that
runs the script. Keep the token out of source control. These optional variables
override the defaults:

| Variable | Default |
| --- | --- |
| `OPENAI_BASE_URL` | `http://127.0.0.1:8888/v1/chat/completions` |
| `OPENAI_MODEL` | `Ministral-3-3B-Instruct-2512-GGUF:Q4_K_M` |

From the repository root, using the .NET 11 SDK:

```sh
dotnet run --file samples/Llm/build.cs -- --plan
dotnet run --file samples/Llm/build.cs
dotnet run --file samples/Llm/build.cs -- --target ExplainWithTools
dotnet run --file samples/Llm/build.cs -- --target InspectPipeline
dotnet run --file samples/Llm/build.cs -- --target ReleaseNotes
dotnet run --file samples/Llm/build.cs -- --target ExplainWithManualTools
```

The plan needs no token and makes no network request. Running `Explain` asks
the model for a short diagnosis and prints it. The request has a two-minute
deadline and an output limit of 1,024 tokens; an incomplete or refused answer
fails this sample target. Adjust these bounds for your local hardware and model.

## MCP tool classes

`ExplainWithTools` passes an ordinary annotated .NET class directly to `Ask`:

```csharp
var answer = await llm.Ask(
    "Retrieve the failing test details and explain the error.",
    tools: new BuildTools(),
    systemPrompt: "Answer in French.",
    maxToolCalls: 4,
    cancellationToken: timeout.Token);
```

[BuildTools.cs](BuildTools.cs) uses `[McpServerToolType]`, `[McpServerTool]`,
and `[Description]`. The same class can be registered with a .NET MCP server
using `WithTools<BuildTools>()`. Its method returns a typed record with
`UseStructuredContent = true`; the SDK generates the input/output schemas and
marshals the result. The sample prints each invocation and displays the final
French explanation in a cyan panel.

Marmotte creates a local MCP client/server session entirely in memory. It sends
the generated tool schemas to the LLM, executes requested methods through MCP,
returns their results, and continues until the model gives a text answer. No
port, external server or JSON schema written by hand is required. The sample
leaves tool selection automatic: the model decides whether to call
`get_test_failure` based on the prompt and the tool's description.

Only public methods annotated with `[McpServerTool]` are exposed. A tool instance
can have constructor dependencies supplied by your script. For a static class,
use `tools: typeof(MyTools)`. Calls execute sequentially, with a default limit of
eight total invocations, configurable through `maxToolCalls`. Unknown tools,
invalid arguments, tool failures, and exceeded limits fail `Ask`. Cancellation
reaches both the model and asynchronous tools.

This example returns predefined failure data. In a real pipeline, replace the
method body with a lookup in your test report. Text and structured MCP results
are supported; media blocks require a different message conversion. The local
session does not import an external MCP host's DI container or client features
such as sampling or elicitation. The caller retains ownership of the tool instance.

## Built-in tools

`InspectPipeline` composes Marmotte's built-in MCP tools:

```csharp
var tools = LlmTools.Combine(
    LlmTools.Dotnet(root).Only(LlmToolNames.Dotnet.Execute),
    LlmTools.Shell(root),
    LlmTools.Git(root).Only(LlmToolNames.Git.Status, LlmToolNames.Git.Log),
    LlmTools.ContinuousIntegration());
```

The prompt asks for CI context, Git status and the latest commit, the SDK version,
and installed runtimes. Tool selection is automatic. Real tool results are sent
to the configured model and the answer is displayed in a panel. Dotnet and Shell
run processes with the script's permissions and environment, in the configured
repository directory; this directory is not a sandbox.

Commands return exit codes and captured output even on failure, allowing a
diagnosis. The target calls `tools.ThrowIfFailed()` after displaying the answer,
so a failed command still fails the target. Each command has a two-minute limit;
this sample also gives the entire exchange a shared two-minute deadline.

Other available tools include restore, build, test, pack, publish, Git diffs,
staging, commits and tags. `Only(...)` selects exact tool names, and `Combine`
also accepts custom MCP classes. See the [built-in tools guide](../../docs/llm.md#built-in-pipeline-tools)
for the complete list, output limits, and failure semantics.

## Release notes since the latest tag

`ReleaseNotes` asks the model to identify the current branch and write English
Markdown release notes from the latest reachable tag to HEAD. Tool selection is
automatic, using public constants:

```csharp
var tools = LlmTools.Combine(
    LlmTools.Git(root).Only(
        LlmToolNames.Git.ChangesSinceTag, LlmToolNames.Git.Status, LlmToolNames.Git.Diff),
    LlmTools.Files(sampleDirectory, writablePaths: ["RELEASE_NOTES.md"])
        .Only(LlmToolNames.Files.Write));
```

`git_changes_since_tag` uses `Git.LatestTag`, returns the branch and commit IDs,
and excludes commits already reachable from the tag. Tags on unrelated branches
are ignored. Its file list compares the tag's tree with HEAD, so local staged,
unstaged and untracked changes do not become release changes.

The prompt asks for the branch, tag and short HEAD SHA, followed by features,
fixes and other changes with supporting commit SHAs. Any local work appears in
a separate **Uncommitted local work** section, based on `git_status` and
`git_diff`. Untracked files are listed by path; their contents are not read.
The model saves the complete draft through `files_write` to
`samples/Llm/RELEASE_NOTES.md`, next to `build.cs`, replacing an existing draft.
The writer is restricted to that filename. The target checks that the output
exists, is nonempty and has a new modification time, then displays the model's
short French confirmation and the absolute path. It does not create a tag or
publish a release. The generated file is ignored by Git.

See the [website walkthrough](../../docs/sample-llm-release-notes.md) for the
complete workflow, setup, tool selection and artifact checks.

Without a tag, the tool uses all available history and compares HEAD with an
empty tree. An empty repository or a tag at HEAD produces an empty commit list.
Detached HEAD, shallow history and truncated results are reported explicitly.
The tool returns at most 50 commits by default (configurable from 1 to 100) and
100 changed paths; the prompt asks the model to label incomplete notes as partial.
For complete CI history, fetch tags and use a full checkout, such as
`fetch-depth: 0` with `actions/checkout`.

```sh
dotnet run --file samples/Llm/build.cs -- --target ReleaseNotes
```

## Manual function calling

`ExplainWithManualTools` demonstrates the underlying exchange in two requests:

1. Define `get_test_failure` with `ChatTool.CreateFunctionTool` and a JSON schema
   for its required `test_name` argument. The initial prompt names the test but
   does not contain its failure details.
2. Call `llm.Complete(messages, options)` with an explicit message history.
   `ToolChoice` requests this function, and parallel calls are disabled so the
   demonstration expects exactly one tool call.
3. Check the returned function name, parse and validate the arguments, then
   execute the local C# `GetTestFailure` function. It returns predefined sample
   data; it does not run tests, read repository files or execute shell commands.
   The console displays the call and its JSON result.
4. Append `new AssistantChatMessage(completion)` and
   `new ToolChatMessage(call.Id, result)` to the history. Matching the original
   call ID connects the result to the model's request.
5. Disable further tool calls and use `llm.Ask(messages, options)` to obtain a
   final explanation in French, displayed in a cyan Spectre.Console panel.

The model and endpoint must support Chat Completions function calling, including
`tools`, `tool_choice` and tool messages. Unsupported endpoints or malformed
calls fail this target; the example does not fabricate a tool call when none
was returned. The two requests share a two-minute deadline. `Explain` remains
the default target and can be used to check ordinary text generation.

In this manual version, the script explicitly dispatches the known local
function. `Complete` and the `Ask` overloads without a `tools` argument never
execute tools. The caller owns the explicit history; no overload retains history
between calls or appends to the supplied sequence.

## Other endpoints and examples

For OpenAI, set `OPENAI_BASE_URL` to `https://api.openai.com/v1`,
`OPENAI_MODEL` to an available model, and `MARMOTTE_DEVOPS_IA_TOKEN` to your API key.
See the [LLM guide](../../docs/llm.md) for generation settings, complete SDK
responses, and an example that preserves a failed build step's result.

For a real xUnit failure explained automatically in a console panel, run the
[LlmTestFailure sample](../LlmTestFailure/README.md). Its pipeline deliberately
exits with code 1 even when the diagnosis succeeds.

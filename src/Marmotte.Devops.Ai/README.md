# Marmotte.Devops.Ai

A small C# DSL for calling OpenAI or an OpenAI-compatible Chat Completions API
from build and deployment scripts. Uses the official `OpenAI` NuGet package.

```csharp
using Marmotte.Devops;
using Marmotte.Devops.Ai;

var llm = Llm.Connect(
    url: "https://api.openai.com/v1",
    token: Env.GetRequired("MARMOTTE_DEVOPS_IA_TOKEN"))
    .Model(Env.GetRequired("OPENAI_MODEL"));

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var answer = await llm.Ask(
    "Explain this test failure: expected HTTP 200, received HTTP 401.",
    systemPrompt: "Help diagnose build failures. Distinguish evidence from hypotheses.",
    cancellationToken: timeout.Token);

Console.WriteLine(answer);
```

`Env.GetRequired` comes from the shared `Marmotte.Devops` dependency. It throws
an error naming the variable when its value is absent, empty or whitespace.

`Connect` and `Model` only configure clients. Without tools, `Ask` sends one request
and returns text; `Complete` returns the SDK's `ChatCompletion`, including token
usage and finish reason. No conversation history is retained. `Ask` rejects
refused, truncated or empty answers; use `Complete` to inspect them yourself.

Pass a .NET MCP tool class directly to enable automatic tool calls:

```csharp
var answer = await llm.Ask("Explain the failed test.", tools: new BuildTools(),
    maxToolCalls: 4, cancellationToken: timeout.Token);
```

`BuildTools` contains public methods annotated with `[McpServerTool]`, normally
in a `[McpServerToolType]` class. Names, descriptions and schemas are derived by
the official MCP SDK. Methods run through an in-process MCP session, including
typed arguments, asynchronous results and cancellation. The caller owns the
instance. Use `typeof(MyTools)` for a static class. Calls are sequential and
limited to eight total invocations by default. Tool errors stop `Ask`.

Both methods also accept `IEnumerable<ChatMessage>` for an explicit conversation.
`Complete` and `Ask` without `tools` never execute tools. They let a script
inspect a tool call, dispatch it, append the matching `ToolChatMessage`, and
request the next response itself. See `ExplainWithTools` for MCP classes and
`ExplainWithManualTools` for the manual exchange in the runnable sample.

The URL can be the API base, including `/v1` when required by the provider, or
the full `/chat/completions` URL. The model must be supported by that endpoint.
API errors and cancellation propagate to the
caller. Supply only the context you intend to send; the library does not collect
files or redact secrets automatically.

Requires .NET 11. Experimental API, subject to change.

See the [LLM guide](https://rflechner.github.io/Marmotte.Devops/docs/llm.html)
and the [runnable sample](https://github.com/rflechner/Marmotte.Devops/tree/main/samples/Llm).

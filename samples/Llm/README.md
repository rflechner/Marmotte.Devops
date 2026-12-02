# LLM calls with Unsloth Desktop

This sample uses the local Marmotte.Devops.Ai project and the official OpenAI
SDK to explain a fictional test failure. It sends only the prompt embedded in
the script.

Start Unsloth Desktop with the model
`unsloth/Inkling-2-Mini-GGUF:UD-Q2_K_XL` and its Chat Completions endpoint at
`http://127.0.0.1:8888/v1/chat/completions`.

Set `MARMOTTE_DEVOPS_IA_TOKEN` to your server token in the environment of the process that
runs the script. Keep the token out of source control. These optional variables
override the defaults:

| Variable | Default |
| --- | --- |
| `OPENAI_BASE_URL` | `http://127.0.0.1:8888/v1/chat/completions` |
| `OPENAI_MODEL` | `unsloth/Inkling-2-Mini-GGUF:UD-Q2_K_XL` |

From the repository root, using the .NET 11 SDK:

```sh
dotnet run --file samples/Llm/build.cs -- --plan
dotnet run --file samples/Llm/build.cs
```

The plan needs no token and makes no network request. Running `Explain` asks
the model for a short diagnosis and prints it. The request has a two-minute
deadline and an output limit of 1,024 tokens; an incomplete or refused answer
fails this sample target. Adjust these bounds for your local hardware and model.

For OpenAI, set `OPENAI_BASE_URL` to `https://api.openai.com/v1`,
`OPENAI_MODEL` to an available model, and `MARMOTTE_DEVOPS_IA_TOKEN` to your API key.
See the [LLM guide](../../docs/llm.md) for generation settings, complete SDK
responses, and an example that preserves a failed build step's result.

For a real xUnit failure explained automatically in a console panel, run the
[LlmTestFailure sample](../LlmTestFailure/README.md). Its pipeline deliberately
exits with code 1 even when the diagnosis succeeds.

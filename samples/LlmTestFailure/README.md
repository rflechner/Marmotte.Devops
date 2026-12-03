# Explain a real failing test

This sample runs real xUnit tests, asks an LLM to explain a failure, and keeps
the pipeline failed. The diagnosis appears in a rounded Spectre.Console panel
after the test results. The model's text is rendered literally, so brackets are
not interpreted as Spectre markup.

## The intentional bug

[DiscountCalculator.cs](Failing.Tests/DiscountCalculator.cs) calculates a
discount using integer division: `discountPercent / 100`. With a 10% discount,
the result is zero, so a price of 100 stays at 100 instead of becoming 90.

[DiscountTests.cs](Failing.Tests/DiscountTests.cs) contains a passing control
test and a real failing assertion for that case. The failing test is marked
`Explicit = true`, and this sample enables it with `--explicit on`. Normal
solution tests skip this intentional failure.

## Run with Unsloth Desktop

Use the .NET 11 SDK, start Unsloth Desktop, and export
`MARMOTTE_DEVOPS_IA_TOKEN` in the environment of the process running the script.
These optional variables override the local defaults:

| Variable | Default |
| --- | --- |
| `OPENAI_BASE_URL` | `http://127.0.0.1:8888/v1/chat/completions` |
| `OPENAI_MODEL` | `unsloth/Inkling-2-Mini-GGUF:UD-Q2_K_XL` |

From the repository root:

```sh
dotnet run --file samples/LlmTestFailure/build.cs -- --plan
dotnet run --file samples/LlmTestFailure/build.cs
```

The plan needs no token, runs no tests and makes no LLM request.
The default run is expected to **exit with code 1**, including when the LLM
successfully explains the failure:

1. `Test` builds and runs the test project, including the intentional failure.
2. The script sends the actual command output and the two source files above
   to the configured model. It includes at most the last 12,000 characters of
   standard output and 4,000 characters of standard error.
3. The explanation is displayed in a cyan panel labelled `LLM diagnosis`.
4. The target returns the original failed command result. `Test` is marked
   failed, the dependent `Pipeline` target does not run, and the script exits 1.

The diagnosis has a two-minute deadline and a maximum output of 1,024 tokens.
If the token is missing, the model is unavailable, the response is incomplete,
or the request times out, a yellow panel explains that diagnosis is unavailable.
The original test failure is still returned. Canceling the build cancels the
request and the remaining pipeline instead of being treated as an optional error.

This example intentionally sends only its small source files and bounded test
output. Review and redact context before adapting it to your own code and logs.
The script does not change code or apply the proposed fix.

## Try the successful path

Change the divisor in `DiscountCalculator.Apply` from `100` to `100m`, then run
the script again. Both tests pass, no LLM request is made, `Pipeline` runs, and
the script exits 0. Restore the intentional bug to repeat the failing demo.

See the [LLM guide](../../docs/llm.md) for the DSL, and the
[simple LLM sample](../Llm/README.md) to check a model connection independently.

#!/usr/bin/env dotnet
#:property PublishAot=false
#:project ../../src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj
#:project ../../src/Marmotte.Devops.Ai/Marmotte.Devops.Ai.csproj

using Marmotte.Devops;
using Marmotte.Devops.Ai;
using OpenAI.Chat;
using static Marmotte.Devops.Build.Targets;

Target("Explain", async cancellationToken =>
{
    var llm = Llm.Connect(
        url: Environment.GetEnvironmentVariable("OPENAI_BASE_URL")
            ?? "http://127.0.0.1:8888/v1/chat/completions",
        token: Env.GetRequired("MARMOTTE_DEVOPS_IA_TOKEN"))
        .Model(Environment.GetEnvironmentVariable("OPENAI_MODEL")
            ?? "unsloth/Inkling-2-Mini-GGUF:UD-Q2_K_XL");

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(120));

    var answer = await llm.Ask(
        """
        Explain in french this test failure and suggest the next check, in at most three sentences:

        Test: GetCustomer_returns_ok_for_authenticated_user
        Expected: HTTP 200 OK
        Actual: HTTP 401 Unauthorized
        Request: GET /customers/42
        Request headers: no Authorization header
        """,
        systemPrompt: "You help diagnose build failures. Distinguish facts from hypotheses.",
        options: new ChatCompletionOptions { MaxOutputTokenCount = 1024 },
        cancellationToken: timeout.Token);

    Console.WriteLine(answer);
});

return await RunTarget(args, defaultTarget: "Explain");

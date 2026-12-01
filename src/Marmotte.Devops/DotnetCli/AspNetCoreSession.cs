namespace Marmotte.Devops.DotnetCli;

/// <summary>A running ASP.NET Core application owned by the caller.</summary>
public sealed class AspNetCoreSession : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime;
    private readonly CancellationToken _lifetimeToken;
    private readonly object _disposeLock = new();
    private Task? _disposeTask;

    internal AspNetCoreSession(Uri? https, Uri? http, CancellationTokenSource lifetime,
        Task<Shell.ShellExecuteResult> completion)
    {
        HttpsUrl = https?.GetLeftPart(UriPartial.Authority);
        HttpUrl = http?.GetLeftPart(UriPartial.Authority);
        _lifetime = lifetime;
        _lifetimeToken = lifetime.Token;
        Completion = completion;
    }

    /// <summary>The announced HTTPS address, or null when HTTPS was not selected.</summary>
    public string? HttpsUrl { get; }

    /// <summary>The announced HTTP address, or null when HTTP was not selected.</summary>
    public string? HttpUrl { get; }

    /// <summary>The HTTPS address when selected, otherwise the HTTP address.</summary>
    public string BaseUrl => HttpsUrl ?? HttpUrl!;

    /// <summary>The process lifetime. Output is streamed to the console, not retained in the result.</summary>
    public Task<Shell.ShellExecuteResult> Completion { get; }

    /// <summary>Waits for a successful HTTP response from a health endpoint on BaseUrl.</summary>
    /// <param name="path">An absolute path on this application, such as /health.</param>
    /// <param name="timeout">Maximum wait, 30 seconds by default.</param>
    /// <param name="httpClient">Optional caller-owned client. Otherwise normal TLS validation is used, without redirects.</param>
    /// <param name="cancellationToken">Cancels this wait, without stopping the application.</param>
    public async Task WaitForHealthCheck(string path = "/health", TimeSpan? timeout = null,
        HttpClient? httpClient = null, CancellationToken cancellationToken = default)
    {
        var origin = new Uri(BaseUrl);
        if (!path.StartsWith('/') || !Uri.TryCreate(origin, path, out var address)
            || address.GetLeftPart(UriPartial.Authority) != origin.GetLeftPart(UriPartial.Authority))
            throw new ArgumentException("The health check must be a path on this application.", nameof(path));

        var duration = timeout ?? TimeSpan.FromSeconds(30);
        if (duration <= TimeSpan.Zero || duration.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken);
        deadline.CancelAfter(duration);
        using var ownedClient = httpClient is null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) : null;
        var client = httpClient ?? ownedClient!;
        Exception? lastFailure = null;

        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (Completion.IsCompleted)
                    await AspNetCore.ThrowExitedAsync(Completion);

                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token);
                    if (response.IsSuccessStatusCode)
                    {
                        if (Completion.IsCompleted)
                            await AspNetCore.ThrowExitedAsync(Completion);
                        return;
                    }

                    lastFailure = new HttpRequestException($"Health check returned HTTP {(int)response.StatusCode}.");
                }
                catch (HttpRequestException ex)
                {
                    lastFailure = ex;
                }
                catch (OperationCanceledException ex) when (!deadline.IsCancellationRequested)
                {
                    lastFailure = ex;
                }

                await Task.WhenAny(Task.Delay(200, deadline.Token), Completion).WaitAsync(deadline.Token);
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && !_lifetimeToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"Health check {address} did not succeed within {duration}.", lastFailure ?? ex);
        }
    }

    /// <summary>Stops the application and its child processes. Safe to call more than once.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_disposeLock)
            return new ValueTask(_disposeTask ??= StopAsync(_lifetime, Completion));
    }

    internal static async Task StopAsync(CancellationTokenSource lifetime, Task<Shell.ShellExecuteResult> completion)
    {
        try
        {
            await lifetime.CancelAsync();
            try
            {
                await completion;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                // Expected when Shell terminates the owned process tree.
            }
        }
        finally
        {
            lifetime.Dispose();
        }
    }
}

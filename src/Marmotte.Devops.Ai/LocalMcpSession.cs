using System.Threading.Channels;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

// Uses the actual MCP server dispatch and client protocol entirely within this process.
internal sealed class LocalMcpSession : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime;
    private readonly McpServer _server;
    private readonly Task _serverTask;
    private McpClient? _client;

    private LocalMcpSession(McpServer server, CancellationToken cancellationToken)
    {
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _server = server;
        _serverTask = server.RunAsync(_lifetime.Token);
    }

    internal McpClient Client => _client!;

    internal static async Task<LocalMcpSession> StartAsync(IEnumerable<McpServerTool> tools, CancellationToken cancellationToken)
    {
        var toServer = Channel.CreateUnbounded<JsonRpcMessage>();
        var toClient = Channel.CreateUnbounded<JsonRpcMessage>();
        var serverTransport = new LocalTransport(toServer, toClient);
        var clientTransport = new LocalTransport(toClient, toServer);
        var options = new McpServerOptions
        {
            ServerInfo = new() { Name = "Marmotte.Devops.Ai.LocalTools", Version = "1.0.0" },
            ToolCollection = new(),
        };
        foreach (var tool in tools)
            options.ToolCollection.Add(tool);

        var session = new LocalMcpSession(McpServer.Create(serverTransport, options), cancellationToken);
        try
        {
            session._client = await McpClient.CreateAsync(new LocalClientTransport(clientTransport),
                new McpClientOptions { ClientInfo = new() { Name = "Marmotte.Devops.Ai", Version = "1.0.0" } },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            await clientTransport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            if (_client is not null)
                await _client.DisposeAsync().ConfigureAwait(false);
            try { await _serverTask.ConfigureAwait(false); }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        }
        finally
        {
            await _server.DisposeAsync().ConfigureAwait(false);
            _lifetime.Dispose();
        }
    }

    private sealed class LocalClientTransport(ITransport transport) : IClientTransport
    {
        public string Name => "Marmotte in-process MCP";

        public Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(transport);
        }
    }

    private sealed class LocalTransport(Channel<JsonRpcMessage> input, Channel<JsonRpcMessage> output) : ITransport
    {
        public string? SessionId => null;
        public ChannelReader<JsonRpcMessage> MessageReader => input.Reader;

        public Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
            => output.Writer.WriteAsync(message, cancellationToken).AsTask();

        public ValueTask DisposeAsync()
        {
            input.Writer.TryComplete();
            output.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}

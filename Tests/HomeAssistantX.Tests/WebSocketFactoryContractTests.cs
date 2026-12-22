using System.Net.WebSockets;
using HomeAssistantX.Authentication;
using HomeAssistantX.Configuration;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Tests.Infrastructure;
using HomeAssistantX.WebSockets;

namespace HomeAssistantX.Tests;

public sealed class WebSocketFactoryContractTests
{
    [Fact]
    public async Task SuppliedConnectionsServeCommandsReconnectsAndAreDisposed()
    {
#if NET
        using var server = new TestHomeAssistantServer();
#else
        // The .NET Framework WebSocket client needs its server in another process.
        using var server = await CrossProcessHomeAssistantServer.StartAsync();
#endif
        var opened = new List<(Uri Uri, ClientWebSocket Socket)>();
        var options = CreateOptions(server.BaseUri, async (uri, cancellationToken) =>
        {
            var socket = new ClientWebSocket();
            await socket.ConnectAsync(uri, cancellationToken);
            lock (opened) opened.Add((uri, socket));
            return socket;
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using (var client = new HomeAssistantWebSocketClient(options))
        {
            using var subscription = await client.SubscribeAsync(
                "subscribe_events", null, (_, _) => Task.CompletedTask, timeout.Token);
            await client.PingAsync(timeout.Token);
            Assert.Equal("/api/websocket", Assert.Single(opened).Uri.AbsolutePath);
            Assert.Equal("ws", opened[0].Uri.Scheme);

#if NET
            await server.DropWebSocketsAsync();
#else
            await server.SendCommandAsync("DROP", "DROPPED");
#endif
            while (opened.Count < 2 || client.State != HomeAssistantConnectionState.Connected)
            {
                await Task.Delay(10, timeout.Token);
            }

            await client.PingAsync(timeout.Token);
            Assert.NotEqual(WebSocketState.Open, opened[0].Socket.State);
        }

        Assert.All(opened, connection => Assert.NotEqual(WebSocketState.Open, connection.Socket.State));
    }

    [Fact]
    public async Task ConnectionsThatAreMissingOrNotOpenAreRejected()
    {
        using var server = new TestHomeAssistantServer();
        var closed = new ClientWebSocket();
        foreach (var supplied in new WebSocket?[] { null, closed })
        {
            using var client = new HomeAssistantWebSocketClient(CreateOptions(server.BaseUri, (_, _) => Task.FromResult(supplied!)));

            var exception = await Assert.ThrowsAsync<HomeAssistantConnectionException>(() => client.ConnectAsync());

            Assert.IsType<InvalidOperationException>(exception.InnerException);
            Assert.Equal(HomeAssistantConnectionState.Faulted, client.State);
        }
    }

    [Fact]
    public async Task ConnectTimeoutAppliesToTheSuppliedFunction()
    {
        using var server = new TestHomeAssistantServer();
        var options = CreateOptions(server.BaseUri, async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("The wait should have been canceled.");
        });
        options.ConnectTimeout = TimeSpan.FromMilliseconds(50);
        using var client = new HomeAssistantWebSocketClient(options);

        var exception = await Assert.ThrowsAsync<HomeAssistantConnectionException>(() => client.ConnectAsync());

        Assert.IsType<TimeoutException>(exception.InnerException);
    }

    private static HomeAssistantClientOptions CreateOptions(
        Uri baseUri,
        Func<Uri, CancellationToken, Task<WebSocket>> factory)
        => new(baseUri, new StaticAccessTokenProvider(TestHomeAssistantServer.AccessToken))
        {
            ReconnectMinimumDelay = TimeSpan.FromMilliseconds(10),
            ReconnectMaximumDelay = TimeSpan.FromMilliseconds(50),
            WebSocketFactory = factory
        };
}

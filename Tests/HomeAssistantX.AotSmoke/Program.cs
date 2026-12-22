using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using HomeAssistantX;
using HomeAssistantX.Authentication;
using HomeAssistantX.Configuration;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Models;
using HomeAssistantX.Services;
using HomeAssistantX.States;

// Runs the published Native AOT binary against the fake Home Assistant in HomeAssistantX.TestServer.
if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: HomeAssistantX.AotSmoke <path to HomeAssistantX.TestServer>");
    return 2;
}

Require(!RuntimeFeature.IsDynamicCodeSupported, "The smoke app must run as Native AOT.");
Require(!JsonSerializer.IsReflectionEnabledByDefault, "Reflection-based serialization must be off.");

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var token = timeout.Token;
using var server = Process.Start(new ProcessStartInfo(args[0])
{
    RedirectStandardInput = true,
    RedirectStandardOutput = true,
    UseShellExecute = false
}) ?? throw new InvalidOperationException("The fake server did not start.");

try
{
    var ready = await server.StandardOutput.ReadLineAsync(token) ?? string.Empty;
    Require(ready.StartsWith("READY ", StringComparison.Ordinal), "The fake server did not report its address.");

    var suppliedConnections = 0;
    var options = new HomeAssistantClientOptions(
        new Uri(ready["READY ".Length..]),
        new StaticAccessTokenProvider("test-access-token"))
    {
        WebSocketFactory = async (uri, cancellationToken) =>
        {
            var socket = new ClientWebSocket();
            await socket.ConnectAsync(uri, cancellationToken);
            suppliedConnections++;
            return socket;
        }
    };
    using var client = new HomeAssistantClient(options);

    await client.WebSocket.ConnectAsync(token);
    Require(suppliedConnections == 1, "The supplied WebSocket connection was not used.");
    Require((await client.System.GetConfigurationAsync(token)).LocationName == "Test Home", "The configuration was not read.");
    Require((await client.Rest.GetStatesAsync(token)).Count > 0, "No states were read over REST.");
    Require((await client.States.GetAllWebSocketAsync(token)).Count > 0, "No states were read over WebSocket.");
    var inventory = await client.Inventory.GetSnapshotAsync(token);
    Require(inventory.Entities.Count > 0, "The inventory was empty.");
    Pass("connect and read");

    var changed = new TaskCompletionSource<HomeAssistantState>(TaskCreationOptions.RunContinuationsAsynchronously);
    using var subscription = await client.States.SubscribeAsync(
        HomeAssistantStateFilter.ForEntities("light.kitchen"),
        (change, _) =>
        {
            if (change.CurrentState is { State: "on" } state)
            {
                changed.TrySetResult(state);
            }

            return Task.CompletedTask;
        },
        cancellationToken: token);
    Require((await CommandAsync("PUBLISH_STATE_CHANGE")).StartsWith("STATE_CHANGE_PUBLISHED ", StringComparison.Ordinal), "No change was sent.");
    var light = await changed.Task.WaitAsync(token);
    Require(light.TryGetAttribute<string>("friendly_name", out var name) && name == "Kitchen light", "The attribute was not read.");
    Pass("state subscription");

    var call = HomeAssistantServiceCall.Create("light", "turn_on")
        .ForEntity("light.kitchen")
        .WithData("brightness_pct", 45)
        .WithData("rgb_color", new[] { 255, 120, 0 })
        .WithData("nested", new Dictionary<string, object?>
        {
            ["at"] = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            ["steps"] = new[] { 1, 2, 3 }.Where(step => step > 1),
            ["none"] = null
        })
        .WithData("custom", JsonSerializer.SerializeToElement(new CustomValue(7), SmokeJsonContext.Default.CustomValue));
    await client.Services.CallAsync(call, token);
    using (var sent = JsonDocument.Parse(await CommandAsync("GET_LAST_SERVICE_CALL")))
    {
        const string expected =
            """
            {"brightness_pct":45,"rgb_color":[255,120,0],"nested":{"at":"2026-01-02T03:04:05.0000000+00:00","steps":[2,3],"none":null},"custom":{"Level":7}}
            """;
        using var data = JsonDocument.Parse(expected);
        Require(
            JsonElement.DeepEquals(data.RootElement, sent.RootElement.GetProperty("service_data")),
            "The service data changed on the wire: " + sent.RootElement.GetRawText());
        Require(
            sent.RootElement.GetProperty("target").GetProperty("entity_id")[0].GetString() == "light.kitchen",
            "The service target changed on the wire.");
    }

    await client.Services.CallRestAsync(call, token);
    Pass("service call");

    try
    {
        light.TryGetAttribute<CustomValue>("friendly_name", out _);
        Require(false, "A type without metadata was accepted.");
    }
    catch (NotSupportedException)
    {
        Pass("types without metadata are reported");
    }

    await subscription.StopAsync(token);
    await client.WebSocket.DisconnectAsync(token);
    Pass("disconnect");
    return 0;
}
catch (Exception exception) when (exception is HomeAssistantException or InvalidOperationException or OperationCanceledException or NotSupportedException)
{
    Console.Error.WriteLine("FAIL " + exception);
    return 1;
}
finally
{
    server.StandardInput.Close();
    if (!server.WaitForExit(5000))
    {
        server.Kill();
    }
}

async Task<string> CommandAsync(string command)
{
    await server.StandardInput.WriteLineAsync(command);
    await server.StandardInput.FlushAsync(token);
    return await server.StandardOutput.ReadLineAsync(token) ?? string.Empty;
}

static void Pass(string step) => Console.WriteLine("PASS " + step);

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

internal sealed record CustomValue(int Level);

[JsonSerializable(typeof(CustomValue))]
internal sealed partial class SmokeJsonContext : JsonSerializerContext
{
}

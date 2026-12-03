using System.Text.Json;
using HomeAssistantX.Mcp;
using HomeAssistantX.Tests.Infrastructure;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace HomeAssistantX.Mcp.Tests;

public sealed class InspectionToolTransportTests
{
    [Fact]
    public async Task HistoryAndLogbookSendExactFiltersAndReportWhenResultsAreTruncated()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var server = new TestHomeAssistantServer
        {
            HistoryResponseJson = """
                [[{"entity_id":"sensor.kitchen_temperature","state":"21.5","last_changed":"2026-08-24T11:00:00Z"},
                  {"entity_id":"sensor.kitchen_temperature","state":"22","last_changed":"2026-08-24T12:00:00Z"}]]
                """,
            LogbookResponseJson = """
                [{"entity_id":"light.kitchen","when":"2026-08-24T12:00:00Z","state":"on"},
                 {"entity_id":"light.kitchen","when":"2026-08-24T12:30:00Z","message":"turned off"}]
                """
        };
        await using var client = await ConnectAsync(server, timeout.Token);
        var query = new Dictionary<string, object?>
        {
            ["entityId"] = "sensor.kitchen_temperature",
            ["startTime"] = "2026-08-24T00:00:00Z",
            ["endTime"] = "2026-08-25T00:00:00Z",
            ["limit"] = 1
        };
        var history = await CallAsync(client, "get_home_history", query, timeout.Token);
        Assert.Equal("21.5", Property(Assert.Single(Property(history, "entries").EnumerateArray()), "state").GetString());
        Assert.True(Property(history, "truncated").GetBoolean());
        var historyPath = Uri.UnescapeDataString(Assert.IsType<string>(server.LastRequestPath));
        Assert.StartsWith("/api/history/period/2026-08-24T00:00:00", historyPath);
        Assert.Contains("filter_entity_id=sensor.kitchen_temperature", historyPath);
        Assert.Contains("end_time=2026-08-25T00:00:00", historyPath);
        Assert.Contains("no_attributes", historyPath);

        query["entityId"] = "light.kitchen";
        var logbook = await CallAsync(client, "get_home_logbook", query, timeout.Token);
        Assert.Equal("on", Assert.Single(Property(logbook, "entries").EnumerateArray()).GetProperty("state").GetString());
        Assert.True(Property(logbook, "truncated").GetBoolean());
        var lastRequest = Assert.IsType<string>(server.LastRequestPath);
        var logbookPath = Uri.UnescapeDataString(lastRequest);
        Assert.StartsWith("/api/logbook/2026-08-24T00:00:00", logbookPath);
        Assert.Contains("entity=light.kitchen", logbookPath);
        Assert.Contains("end_time=2026-08-25T00:00:00", logbookPath);

        query["endTime"] = "2026-09-01T00:00:00Z";
        var tooLong = await client.CallToolAsync("get_home_logbook", query, cancellationToken: timeout.Token);
        Assert.True(tooLong.IsError);
        Assert.Contains("seven days", Assert.IsType<TextContentBlock>(Assert.Single(tooLong.Content)).Text);
        Assert.Equal(lastRequest, server.LastRequestPath);

        query["startTime"] = "2026-10-25T02:30:00";
        query["endTime"] = "2026-10-25T03:30:00+01:00";
        var noOffset = await client.CallToolAsync("get_home_history", query, cancellationToken: timeout.Token);
        Assert.True(noOffset.IsError);
        Assert.Contains("UTC offsets", Assert.IsType<TextContentBlock>(Assert.Single(noOffset.Content)).Text);
        Assert.Equal(lastRequest, server.LastRequestPath);

        query["entityId"] = "sensor.kitchen_temperature";
        query["startTime"] = "2026-08-24T00:00:00Z";
        query["endTime"] = "2026-08-25T00:00:00Z";
        server.HistoryResponseJson = """
            [[{"entity_id":"sensor.other","state":"10","last_changed":"2026-08-24T11:00:00Z"}]]
            """;
        var wrongEntity = await client.CallToolAsync("get_home_history", query, cancellationToken: timeout.Token);
        Assert.True(wrongEntity.IsError);
    }

    [Fact]
    public async Task StateAndDashboardToolsReadExactTargetsWithExplicitDetail()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var server = new TestHomeAssistantServer
        {
            LovelaceConfigurationResponseJson = """
                {"views":[{"path":"kitchen","title":"Kitchen","cards":[{"type":"tile","entity":"light.kitchen"}]},
                          {"path":"garage","title":"Garage","cards":[{"type":"tile","entity":"cover.garage"}]}]}
                """
        };
        await using var client = await ConnectAsync(server, timeout.Token);
        var args = new Dictionary<string, object?> { ["entityId"] = "sensor.kitchen_temperature" };
        var state = await CallAsync(client, "get_home_entity_state", args, timeout.Token);
        Assert.Equal("/api/states/sensor.kitchen_temperature", server.LastRequestPath);
        Assert.Equal("sensor.kitchen_temperature", Property(state, "entityId").GetString());
        Assert.Equal("21.5", Property(state, "state").GetString());
        Assert.Equal(DateTimeOffset.Parse("2026-08-25T12:00:00Z"), Property(state, "lastChanged").GetDateTimeOffset());
        Assert.DoesNotContain("friendly_name", state.GetRawText());
        args["includeAttributes"] = true;
        var stateWithAttributes = await CallAsync(client, "get_home_entity_state", args, timeout.Token);
        Assert.Equal("Kitchen temperature", Property(stateWithAttributes, "attributes").GetProperty("friendly_name").GetString());

        var dashboards = await CallAsync(client, "list_home_dashboards", new Dictionary<string, object?>(), timeout.Token);
        var dashboard = Assert.Single(dashboards.EnumerateArray());
        var dashboardPath = dashboard.GetProperty("url_path").GetString();
        Assert.Equal("house-main", dashboardPath);

        args = new Dictionary<string, object?> { ["urlPath"] = dashboardPath };
        var summary = await CallAsync(client, "get_home_dashboard", args, timeout.Token);
        Assert.Equal(2, Property(summary, "views").GetArrayLength());
        Assert.DoesNotContain("cover.garage", summary.GetRawText());
        args["viewPath"] = "garage";
        var view = await CallAsync(client, "get_home_dashboard", args, timeout.Token);
        var card = Assert.Single(Property(view, "configuration").GetProperty("cards").EnumerateArray());
        Assert.Equal("cover.garage", card.GetProperty("entity").GetString());
        Assert.DoesNotContain("light.kitchen", view.GetRawText());
        using var command = JsonDocument.Parse(Assert.IsType<string>(server.GetLastWebSocketCommand("lovelace/config")));
        Assert.Equal("house-main", command.RootElement.GetProperty("url_path").GetString());

        server.DashboardConfigurationNotFound = true;
        var generated = await client.CallToolAsync("get_home_dashboard", new Dictionary<string, object?>(), cancellationToken: timeout.Token);
        Assert.True(generated.IsError);
        Assert.Contains("no saved configuration", Assert.IsType<TextContentBlock>(Assert.Single(generated.Content)).Text);
    }

    [Fact]
    public async Task LivePowerToolRanksAndLimitsDevicesWithoutLimitingTheSubtotal()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var server = new TestHomeAssistantServer
        {
            EnergyPreferencesResponseJson = """
                {"energy_sources":[],"device_consumption":[
                    {"stat_consumption":"sensor.small_energy","stat_rate":"sensor.small_power"},
                    {"stat_consumption":"sensor.large_energy","stat_rate":"sensor.large_power"}
                ]}
                """
        };
        server.SetStates("""
            [{"entity_id":"sensor.small_power","state":"20","attributes":{"unit_of_measurement":"W"}},
             {"entity_id":"sensor.large_power","state":"90","attributes":{"unit_of_measurement":"W"}}]
            """);
        await using var client = await ConnectAsync(server, timeout.Token);

        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        Assert.True(Assert.Single(tools, tool => tool.Name == "get_home_live_power").ProtocolTool.Annotations?.ReadOnlyHint);
        var result = await CallAsync(client, "get_home_live_power",
            new Dictionary<string, object?> { ["maxDevices"] = 1 }, timeout.Token);
        Assert.Equal("Unavailable", Property(result, "homeConsumptionBasis").GetString());
        Assert.Equal(110d, Property(result, "trackedDeviceWatts").GetDouble());
        Assert.Equal(2, Property(result, "totalDeviceMeters").GetInt32());
        var meter = Assert.Single(Property(result, "devices").EnumerateArray());
        Assert.Equal("sensor.large_energy", Property(meter, "statisticId").GetString());
        Assert.True(Property(meter, "countedInTrackedPower").GetBoolean());
        var reading = Property(meter, "reading");
        Assert.Equal(90d, Property(reading, "watts").GetDouble());
        Assert.Equal("Available", Property(reading, "status").GetString());

        var error = await client.CallToolAsync("get_home_live_power",
            new Dictionary<string, object?> { ["maxDevices"] = 0 }, cancellationToken: timeout.Token);
        Assert.True(error.IsError);
    }

    private static async Task<McpClient> ConnectAsync(TestHomeAssistantServer server, CancellationToken cancellationToken)
    {
        var executable = Environment.GetEnvironmentVariable("HOMEASSISTANTX_MCP_TEST_EXECUTABLE")
            ?? Path.Combine(Path.GetDirectoryName(typeof(HomeAssistantMcpAccess).Assembly.Location)!,
                "HomeAssistantX.Mcp" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "HomeAssistantX inspection",
            Command = executable,
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["HOMEASSISTANTX_URL"] = server.BaseUri.ToString(),
                ["HOMEASSISTANTX_TOKEN"] = TestHomeAssistantServer.AccessToken,
                ["HOMEASSISTANTX_MCP_ALLOW_CHANGES"] = "false"
            }
        });
        return await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
    }

    private static async Task<JsonElement> CallAsync(
        McpClient client, string tool, Dictionary<string, object?> args, CancellationToken cancellationToken)
    {
        var result = await client.CallToolAsync(tool, args, cancellationToken: cancellationToken);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.False(result.IsError ?? false, text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    private static JsonElement Property(JsonElement value, string name) =>
        value.EnumerateObject().Single(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)).Value;
}

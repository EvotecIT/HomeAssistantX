using System.Text.Json;
using HomeAssistantX.Mcp;
using HomeAssistantX.Tests.Infrastructure;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace HomeAssistantX.Mcp.Tests;

public sealed class EnergyToolTransportTests
{
    [Fact]
    public async Task StdioPreviewAndApplyReachTheSharedSourceAndDeviceEditor()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EnergyPreferencesResponseJson = """
                {"energy_sources":[{"type":"solar","stat_energy_from":"sensor.pv","name":"Old name",
                    "config_entry_solar_forecast":["existing-forecast"]}],"device_consumption":[{"stat_consumption":"sensor.circuit","name":"Circuit"},
                    {"stat_consumption":"sensor.retired"}]}
                """,
            RecorderMetadataResponseJson = """
                [{"statistic_id":"sensor.pv","source":"recorder","unit_class":"energy","has_sum":true,"has_mean":false}]
                """
        };
        var executable = Environment.GetEnvironmentVariable("HOMEASSISTANTX_MCP_TEST_EXECUTABLE")
            ?? Path.Combine(Path.GetDirectoryName(typeof(HomeAssistantMcpAccess).Assembly.Location)!,
                "HomeAssistantX.Mcp" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "HomeAssistantX Energy editor",
            Command = executable,
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["HOMEASSISTANTX_URL"] = server.BaseUri.ToString(),
                ["HOMEASSISTANTX_TOKEN"] = TestHomeAssistantServer.AccessToken,
                ["HOMEASSISTANTX_MCP_ALLOW_CHANGES"] = "true"
            }
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        foreach (var name in new[] { "preview_home_energy_edit", "apply_home_energy_edit" })
        {
            var schema = Assert.Single(tools, tool => tool.Name == name).JsonSchema;
            var sourceSchema = schema.GetProperty("properties").GetProperty("edit").GetProperty("properties")
                .GetProperty("sources").GetProperty("items");
            Assert.Contains(sourceSchema.GetProperty("required").EnumerateArray(), field => field.GetString() == "fields");
            var patch = sourceSchema.GetProperty("properties").GetProperty("fields");
            Assert.False(patch.TryGetProperty("required", out _));
            var fields = patch.GetProperty("properties");
            Assert.Equal(new[] { "string", "null" }, fields.GetProperty("stat_energy_from").GetProperty("type")
                .EnumerateArray().Select(type => type.GetString()));
            Assert.Equal(new[] { "number", "null" }, fields.GetProperty("number_energy_price").GetProperty("type")
                .EnumerateArray().Select(type => type.GetString()));
            Assert.True(fields.GetProperty("power_config").GetProperty("properties").TryGetProperty("stat_rate_to", out _));
        }

        var edit = new
        {
            devices = new[]
            {
                new { statisticId = "sensor.outlet_energy", upstreamStatisticId = "sensor.circuit", powerEntityId = "sensor.outlet_power" }
            },
            sources = new[]
            {
                new { type = "solar", matchStatisticId = "sensor.pv", fields = JsonSerializer.Deserialize<JsonElement>("""{"name":null}""") }
            },
            deviceRemovals = new[] { new { statisticId = "sensor.retired" } }
        };

        var preview = await client.CallToolAsync("preview_home_energy_edit",
            new Dictionary<string, object?> { ["edit"] = edit }, cancellationToken: timeout.Token);
        var previewText = Assert.IsType<TextContentBlock>(Assert.Single(preview.Content)).Text;
        Assert.False(preview.IsError ?? false, previewText);
        using var draft = JsonDocument.Parse(previewText);
        Assert.True(draft.RootElement.EnumerateObject().Single(p =>
            string.Equals(p.Name, "canApply", StringComparison.OrdinalIgnoreCase)).Value.GetBoolean());
        var revision = draft.RootElement.EnumerateObject().Single(p =>
            string.Equals(p.Name, "revision", StringComparison.OrdinalIgnoreCase)).Value.GetString();

        var applied = await client.CallToolAsync("apply_home_energy_edit", new Dictionary<string, object?>
        {
            ["edit"] = edit, ["expectedRevision"] = revision
        }, cancellationToken: timeout.Token);
        var applyText = Assert.IsType<TextContentBlock>(Assert.Single(applied.Content)).Text;
        Assert.False(applied.IsError ?? false, applyText);
        using var saved = JsonDocument.Parse(server.EnergyPreferencesResponseJson);
        var devices = saved.RootElement.GetProperty("device_consumption");
        Assert.Equal(2, devices.GetArrayLength());
        Assert.Equal("Circuit", devices[0].GetProperty("name").GetString());
        Assert.Equal("sensor.outlet_power", devices[1].GetProperty("stat_rate").GetString());
        Assert.Equal("sensor.circuit", devices[1].GetProperty("included_in_stat").GetString());
        var source = Assert.Single(saved.RootElement.GetProperty("energy_sources").EnumerateArray());
        Assert.Equal("sensor.pv", source.GetProperty("stat_energy_from").GetString());
        Assert.False(source.TryGetProperty("name", out _));
        Assert.Equal("existing-forecast", source.GetProperty("config_entry_solar_forecast")[0].GetString());
    }
}

using System.Text.Json;
using HomeAssistantX.Mcp;
using HomeAssistantX.Tests.Infrastructure;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace HomeAssistantX.Mcp.Tests;

public sealed class EnergyToolTransportTests
{
    [Fact]
    public async Task StdioPreviewAndApplyReachTheSharedEnergyEditor()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EnergyPreferencesResponseJson = """
                {"energy_sources":[],"device_consumption":[{"stat_consumption":"sensor.circuit","name":"Circuit"}]}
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
        var edit = new
        {
            devices = new[]
            {
                new { statisticId = "sensor.outlet_energy", upstreamStatisticId = "sensor.circuit", powerEntityId = "sensor.outlet_power" }
            }
        };

        var preview = await client.CallToolAsync("preview_home_energy_edit",
            new Dictionary<string, object?> { ["edit"] = edit }, cancellationToken: timeout.Token);
        var previewText = Assert.IsType<TextContentBlock>(Assert.Single(preview.Content)).Text;
        Assert.False(preview.IsError ?? false, previewText);
        using var draft = JsonDocument.Parse(previewText);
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
        Assert.Equal("Circuit", devices[0].GetProperty("name").GetString());
        Assert.Equal("sensor.outlet_power", devices[1].GetProperty("stat_rate").GetString());
        Assert.Equal("sensor.circuit", devices[1].GetProperty("included_in_stat").GetString());
    }
}

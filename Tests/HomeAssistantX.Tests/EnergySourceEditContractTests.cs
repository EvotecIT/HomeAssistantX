#if NET10_0
using System.Text.Json;
using HomeAssistantX.Energy;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Tests.Infrastructure;

namespace HomeAssistantX.Tests;

public sealed class EnergySourceEditContractTests
{
    [Fact]
    public async Task BatchPreviewsAndSavesAllAffectedCollectionsWhilePreservingOtherSettings()
    {
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EnergyPreferencesResponseJson = """
                {"energy_sources":[
                    {"type":"grid","stat_energy_from":"sensor.import","cost_adjustment_day":0.55,"entity_energy_price":"sensor.tariff"},
                    {"type":"gas","stat_energy_from":"sensor.gas","name":"Existing gas","entity_energy_price":null,"number_energy_price":1.8}
                ],"device_consumption":[
                    {"stat_consumption":"sensor.circuit"},
                    {"stat_consumption":"sensor.old_strip","included_in_stat":"sensor.circuit"},
                    {"stat_consumption":"sensor.outlet","included_in_stat":"sensor.old_strip"}
                ],"device_consumption_water":[
                    {"stat_consumption":"sensor.shower"},{"stat_consumption":"sensor.washer"}
                ]}
                """,
            RecorderMetadataResponseJson = Metadata(
                ("sensor.import", "energy", true), ("sensor.export", "energy", true), ("sensor.pv", "energy", true),
                ("sensor.discharge", "energy", true), ("sensor.charge", "energy", true), ("sensor.flow", "volume_flow_rate", false),
                ("sensor.water", "volume", true))
        };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Sources = new[]
            {
                Source("grid", """{"stat_energy_to":"sensor.export","number_energy_price_export":0.08}""", "sensor.import"),
                Source("solar", """{"stat_energy_from":"sensor.pv","config_entry_solar_forecast":["forecast-id"]}"""),
                Source("battery", """{"stat_energy_from":"sensor.discharge","stat_energy_to":"sensor.charge","capacity":5}"""),
                Source("water", """{"stat_energy_from":"sensor.water","stat_rate":"sensor.flow","number_energy_price":1.5}""")
            },
            DeviceRemovals = new HomeAssistantEnergyDeviceRemoval[]
            {
                new() { StatisticId = "sensor.old_strip", ReparentChildren = true },
                new() { StatisticId = "sensor.shower", Water = true }
            }
        };

        var preview = await client.Energy.PreviewEditAsync(edit);
        Assert.True(preview.CanApply);
        Assert.Empty(preview.ValidationIssues);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
        var update = preview.Update;
        var sources = update.EnergySources!.Value;
        Assert.Equal("sensor.tariff", sources[0].GetProperty("entity_energy_price").GetString());
        Assert.Equal(0.55, sources[0].GetProperty("cost_adjustment_day").GetDouble());
        Assert.Equal("sensor.export", sources[0].GetProperty("stat_energy_to").GetString());
        Assert.Equal(0.08, sources[0].GetProperty("number_energy_price_export").GetDouble());
        Assert.Equal("Existing gas", sources[1].GetProperty("name").GetString());
        Assert.Equal(1.8, sources[1].GetProperty("number_energy_price").GetDouble());
        Assert.Equal("forecast-id", sources[2].GetProperty("config_entry_solar_forecast")[0].GetString());
        Assert.Equal("sensor.discharge", sources[3].GetProperty("stat_energy_from").GetString());
        Assert.Equal("sensor.charge", sources[3].GetProperty("stat_energy_to").GetString());
        Assert.Equal("sensor.flow", sources[4].GetProperty("stat_rate").GetString());
        Assert.Equal(JsonValueKind.Null, sources[4].GetProperty("entity_energy_price").ValueKind);
        Assert.Equal("sensor.circuit", update.DeviceConsumption!.Value[1].GetProperty("included_in_stat").GetString());

        var result = await client.Energy.ApplyEditAsync(edit, preview.Revision);
        Assert.True(result.Changed);
        Assert.True(JsonElement.DeepEquals(sources, result.Preferences.EnergySources));
        Assert.Equal("sensor.washer", Assert.Single(result.Preferences.DeviceConsumptionWater.EnumerateArray())
            .GetProperty("stat_consumption").GetString());
        using var command = JsonDocument.Parse(server.GetLastWebSocketCommand("energy/save_prefs")!);
        Assert.True(JsonElement.DeepEquals(update.DeviceConsumptionWater!.Value,
            command.RootElement.GetProperty("device_consumption_water")));
    }

    [Fact]
    public async Task ApplyRechecksRecorderMetadataBeforeSavingTheReviewedSource()
    {
        using var server = new TestHomeAssistantServer { RecorderMetadataResponseJson = "[]" };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Sources = new[] { Source("water", """{"stat_energy_from":"sensor.water"}""") }
        };

        var pending = await client.Energy.PreviewEditAsync(edit);
        Assert.True(pending.CanApply);
        Assert.Equal("metadata_missing", Assert.Single(pending.ValidationIssues).Code);

        server.RecorderMetadataResponseJson = Metadata(("sensor.water", "energy", false));
        var incompatible = await client.Energy.PreviewEditAsync(edit);
        Assert.False(incompatible.CanApply);
        Assert.Equal(new[] { "aggregation_mismatch", "unit_class_mismatch" },
            incompatible.ValidationIssues.Select(issue => issue.Code));
        Assert.Equal(pending.Revision, incompatible.Revision);
        await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(
            () => client.Energy.ApplyEditAsync(edit, pending.Revision));
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    [Fact]
    public async Task ApplyRejectsAnInterveningDeviceChangeDuringMetadataValidation()
    {
        using var server = new TestHomeAssistantServer
        {
            RecorderMetadataResponseJson = Metadata(("sensor.pv", "energy", true)),
            EnergyPreferencesResponseJson = """{"energy_sources":[],"device_consumption":[]}"""
        };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit { Sources = new[] { Source("solar", """{"stat_energy_from":"sensor.pv"}""") } };
        var preview = await client.Energy.PreviewEditAsync(edit);
        server.EnergyPreferencesOnRecorderMetadataRequest = """
            {"energy_sources":[],"device_consumption":[{"stat_consumption":"sensor.concurrent"}]}
            """;

        var error = await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(
            () => client.Energy.ApplyEditAsync(edit, preview.Revision));
        Assert.Contains("changed after preview", error.Message);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    [Fact]
    public async Task RemovingAParentWithRetainedChildrenRequiresExplicitReparenting()
    {
        using var server = new TestHomeAssistantServer
        {
            EnergyPreferencesResponseJson = """
                {"energy_sources":[],"device_consumption":[],"device_consumption_water":[
                    {"stat_consumption":"sensor.main_water"},
                    {"stat_consumption":"sensor.shower","included_in_stat":"sensor.main_water"}
                ]}
                """
        };
        using var client = TestClientFactory.Create(server);
        var removal = new HomeAssistantEnergyDeviceRemoval { StatisticId = "sensor.main_water", Water = true };
        var edit = new HomeAssistantEnergyEdit { DeviceRemovals = new[] { removal } };

        var error = await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(() => client.Energy.PreviewEditAsync(edit));
        Assert.Contains("retained child", error.Message);
        removal.ReparentChildren = true;
        var preview = await client.Energy.PreviewEditAsync(edit);
        var child = Assert.Single(preview.Update.DeviceConsumptionWater!.Value.EnumerateArray());
        Assert.Equal("sensor.shower", child.GetProperty("stat_consumption").GetString());
        Assert.False(child.TryGetProperty("included_in_stat", out _));
        Assert.Null(preview.Update.DeviceConsumption);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"stat_rate\":\"sensor.other_power\"")]
    public async Task ReadbackRejectsMissingOrWrongDirectPowerDerivedByCore(string returnedRate)
    {
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EnergyPreferencesResponseJson = """{"energy_sources":[],"device_consumption":[]}""",
            RecorderMetadataResponseJson = Metadata(("sensor.grid_power", "power", false)),
            EnergyPostSavePreferencesResponseJson =
                "{\"energy_sources\":[{\"type\":\"grid\",\"cost_adjustment_day\":0,\"power_config\":{\"stat_rate\":\"sensor.grid_power\"}"
                + returnedRate + "}],\"device_consumption\":[]}"
        };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Sources = new[] { Source("grid", """{"power_config":{"stat_rate":"sensor.grid_power"}}""") }
        };
        var preview = await client.Energy.PreviewEditAsync(edit);

        var error = await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(
            () => client.Energy.ApplyEditAsync(edit, preview.Revision));
        Assert.Contains("saved Energy preferences differ", error.Message);
    }

    [Fact]
    public async Task FirstSourceCanBePreviewedAndSavedBeforeEnergyIsConfigured()
    {
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EnergyPreferencesNotConfigured = true,
            EnergyPreferencesResponseJson = """{"energy_sources":[],"device_consumption":[],"device_consumption_water":[]}""",
            RecorderMetadataResponseJson = Metadata(("sensor.pv", "energy", true))
        };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit { Sources = new[] { Source("solar", """{"stat_energy_from":"sensor.pv"}""") } };
        var preview = await client.Energy.PreviewEditAsync(edit);
        Assert.True(preview.CanApply);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));

        var result = await client.Energy.ApplyEditAsync(edit, preview.Revision);
        var solar = Assert.Single(result.Preferences.EnergySources.EnumerateArray());
        Assert.Equal("sensor.pv", solar.GetProperty("stat_energy_from").GetString());
    }

    [Fact]
    public async Task ReadbackAcceptsCoreDerivedPowerButDetectsUnappliedWaterRemoval()
    {
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EnergyPreferencesResponseJson = """
                {"energy_sources":[],"device_consumption":[],"device_consumption_water":[{"stat_consumption":"sensor.washer"}]}
                """,
            RecorderMetadataResponseJson = Metadata(("sensor.grid_power", "power", false)),
            EnergyPostSavePreferencesResponseJson = """
                {"energy_sources":[{"type":"grid","cost_adjustment_day":0.0,"power_config":{"stat_rate_inverted":"sensor.grid_power"},
                    "stat_rate":"sensor.energy_grid_virtual"}],"device_consumption":[],"device_consumption_water":[]}
                """
        };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Sources = new[] { Source("grid", """{"power_config":{"stat_rate_inverted":"sensor.grid_power"}}""") },
            DeviceRemovals = new[] { new HomeAssistantEnergyDeviceRemoval { StatisticId = "sensor.washer", Water = true } }
        };
        var preview = await client.Energy.PreviewEditAsync(edit);
        var original = server.EnergyPreferencesResponseJson;
        var result = await client.Energy.ApplyEditAsync(edit, preview.Revision);
        Assert.Equal("sensor.energy_grid_virtual", result.Preferences.EnergySources[0].GetProperty("stat_rate").GetString());
        Assert.Empty(result.Preferences.DeviceConsumptionWater.EnumerateArray());

        server.EnergyPreferencesResponseJson = original;
        server.EnergyPostSavePreferencesResponseJson = server.EnergyPostSavePreferencesResponseJson.Replace(
            "\"device_consumption_water\":[]", "\"device_consumption_water\":[{\"stat_consumption\":\"sensor.washer\"}]");
        var error = await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(
            () => client.Energy.ApplyEditAsync(edit, preview.Revision));
        Assert.Contains("saved Energy preferences differ", error.Message);
    }

    [Theory]
    [InlineData("battery", "{\"stat_energy_from\":\"sensor.charge\"}", "required")]
    [InlineData("grid", "{\"stat_energy_from\":\"origin:grid\",\"number_energy_price\":0.2}", "External")]
    [InlineData("grid", "{\"power_config\":{\"stat_rate_from\":\"sensor.one\"}}", "Power configuration")]
    [InlineData("solar", "{\"stat_energy_from\":\"sensor.pv\",\"stat_cost\":\"sensor.cost\"}", "not editable")]
    public async Task PreviewRejectsInvalidSourceShapesBeforeQueryingMetadata(string type, string fields, string detail)
    {
        using var server = new TestHomeAssistantServer();
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit { Sources = new[] { Source(type, fields) } };

        var error = await Assert.ThrowsAsync<ArgumentException>(() => client.Energy.PreviewEditAsync(edit));
        Assert.Contains(detail, error.Message);
        Assert.Null(server.GetLastWebSocketCommand("recorder/get_statistics_metadata"));
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    private static HomeAssistantEnergySourceEdit Source(string type, string fields, string? match = null) => new()
    {
        Type = type,
        MatchStatisticId = match,
        Fields = JsonSerializer.Deserialize<JsonElement>(fields)
    };

    private static string Metadata(params (string Id, string UnitClass, bool Total)[] values) =>
        JsonSerializer.Serialize(values.Select(value => new
        {
            statistic_id = value.Id,
            source = "recorder",
            unit_class = value.UnitClass,
            has_sum = value.Total,
            has_mean = !value.Total
        }));
}
#endif

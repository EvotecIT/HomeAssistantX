#if NET10_0
using System.Text.Json;
using HomeAssistantX.Energy;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Tests.Infrastructure;

namespace HomeAssistantX.Tests;

public sealed class ScopedConfigurationContractTests
{
    [Fact]
    public async Task EditReplacesTheSelectedSensorsAndPreservesUnrelatedFieldsInSavedPreferences()
    {
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EnergyPreferencesResponseJson = """
                {"energy_sources":[
                    {"type":"grid","provider_extension":{"keep":true}},
                    {"type":"gas","stat_energy_from":"sensor.old_gas","stat_cost":"sensor.old_gas","number_energy_price":5}
                ],"device_consumption":[
                    {"stat_consumption":"sensor.old_outlet","name":"Outlet","provider_extension":7},
                    {"stat_consumption":"sensor.child","included_in_stat":"sensor.old_outlet"}
                ],"device_consumption_water":[{"stat_consumption":"sensor.shower"}]}
                """
        };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Gas = new() { StatisticId = "sensor.gas", UnitPriceEntityId = "sensor.gas_price" },
            Devices = new HomeAssistantEnergyDeviceEdit[]
            {
                new()
                {
                    StatisticId = "sensor.new_outlet", ReplacesStatisticId = "sensor.old_outlet",
                    UpstreamStatisticId = "sensor.circuit", PowerEntityId = "sensor.outlet_power"
                },
                new() { StatisticId = "sensor.circuit", PowerEntityId = "sensor.circuit_power" }
            }
        };

        var preview = await client.Energy.PreviewEditAsync(edit);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
        var result = await client.Energy.ApplyEditAsync(edit, preview.Revision);

        Assert.True(result.Changed);
        Assert.True(result.Validation.GetProperty("future_validation").GetProperty("valid").GetBoolean());
        var devices = result.Preferences.DeviceConsumption;
        Assert.Equal("sensor.new_outlet", devices[0].GetProperty("stat_consumption").GetString());
        Assert.Equal("sensor.circuit", devices[0].GetProperty("included_in_stat").GetString());
        Assert.Equal("sensor.outlet_power", devices[0].GetProperty("stat_rate").GetString());
        Assert.Equal("Outlet", devices[0].GetProperty("name").GetString());
        Assert.Equal(7, devices[0].GetProperty("provider_extension").GetInt32());
        Assert.Equal("sensor.new_outlet", devices[1].GetProperty("included_in_stat").GetString());
        Assert.Equal("sensor.shower", result.Preferences.DeviceConsumptionWater[0].GetProperty("stat_consumption").GetString());
        var gas = result.Preferences.EnergySources[1];
        Assert.Equal("sensor.gas", gas.GetProperty("stat_energy_from").GetString());
        Assert.Equal("sensor.gas_price", gas.GetProperty("entity_energy_price").GetString());
        Assert.Equal(JsonValueKind.Null, gas.GetProperty("stat_cost").ValueKind);
        Assert.Equal(JsonValueKind.Null, gas.GetProperty("number_energy_price").ValueKind);
        Assert.True(result.Preferences.EnergySources[0].GetProperty("provider_extension").GetProperty("keep").GetBoolean());
        using var command = JsonDocument.Parse(server.GetLastWebSocketCommand("energy/save_prefs")!);
        Assert.False(command.RootElement.TryGetProperty("device_consumption_water", out _));
    }

    [Fact]
    public async Task StaleEditCannotOverwriteAnInterveningDashboardChange()
    {
        using var server = new TestHomeAssistantServer();
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Devices = new[] { new HomeAssistantEnergyDeviceEdit { StatisticId = "sensor.new_outlet" } }
        };
        var preview = await client.Energy.PreviewEditAsync(edit);

        server.EnergyPreferencesResponseJson = """{"energy_sources":[],"device_consumption":[{"stat_consumption":"sensor.concurrent"}]}""";
        var failure = await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(
            () => client.Energy.ApplyEditAsync(edit, preview.Revision));
        Assert.Contains("changed after preview", failure.Message);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    [Fact]
    public async Task ApplyingADifferentEditWithTheSamePreviewCannotSave()
    {
        using var server = new TestHomeAssistantServer();
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Devices = new[] { new HomeAssistantEnergyDeviceEdit { StatisticId = "sensor.reviewed_outlet" } }
        };
        var preview = await client.Energy.PreviewEditAsync(edit);

        edit.Devices[0].StatisticId = "sensor.different_outlet";
        var failure = await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(
            () => client.Energy.ApplyEditAsync(edit, preview.Revision));
        Assert.Contains("changed after preview", failure.Message);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }


    [Theory]
    [InlineData("sensor.outlet", "cycle")]
    [InlineData("sensor.missing", "missing")]
    public async Task PreviewRejectsAnInvalidUpstreamRelationship(string parent, string reason)
    {
        using var server = new TestHomeAssistantServer();
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Devices = new[] { new HomeAssistantEnergyDeviceEdit { StatisticId = "sensor.outlet", UpstreamStatisticId = parent } }
        };

        var failure = await Assert.ThrowsAsync<HomeAssistantConfigurationEditException>(() => client.Energy.PreviewEditAsync(edit));
        Assert.Contains(reason, failure.Message);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    [Fact]
    public async Task PreviewRejectsUnitPriceForAnExternalGasStatistic()
    {
        using var server = new TestHomeAssistantServer
        {
            EnergyPreferencesResponseJson = """{"energy_sources":[{"type":"gas","stat_energy_from":"sensor.gas"}],"device_consumption":[]}"""
        };
        using var client = TestClientFactory.Create(server);
        var edit = new HomeAssistantEnergyEdit
        {
            Gas = new() { StatisticId = "provider:gas", UnitPriceEntityId = "sensor.gas_price" }
        };

        var failure = await Assert.ThrowsAsync<ArgumentException>(() => client.Energy.PreviewEditAsync(edit));
        Assert.Contains("requires a sensor entity", failure.Message);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    [Fact]
    public async Task RegistryMovePreservesEffectiveAreaAndDisableKeepsEntityIdentity()
    {
        using var server = new TestHomeAssistantServer
        {
            PersistScopedConfiguration = true,
            EditableDeviceRegistryJson = """[{"id":"device-1","area_id":null,"name":"Gate"}]""",
            ExtendedEntityRegistryResponseJson = """
                {"cover.gate":{"entity_id":"cover.gate","device_id":"device-1","area_id":"garage","platform":"test"},
                 "cover.retired":{"entity_id":"cover.retired","device_id":"device-1","platform":"test"}}
                """
        };
        using var client = TestClientFactory.Create(server);

        var moved = await client.Registries.MoveEntityAreaToDeviceAsync("cover.gate", "garage");
        Assert.Equal("cover.gate", moved.EntityId);
        Assert.Null(moved.AreaId);
        using var devices = JsonDocument.Parse(server.EditableDeviceRegistryJson!);
        Assert.Equal("garage", devices.RootElement[0].GetProperty("area_id").GetString());

        var disabled = await client.Registries.DisableEntityAsync("cover.retired");
        Assert.Equal("cover.retired", disabled.EntityId);
        Assert.Equal("user", disabled.DisabledBy);
        using var request = JsonDocument.Parse(server.GetLastWebSocketCommand("config/entity_registry/update")!);
        Assert.False(request.RootElement.TryGetProperty("new_entity_id", out _));
        Assert.Null(server.GetLastWebSocketCommand("call_service"));
    }
}
#endif

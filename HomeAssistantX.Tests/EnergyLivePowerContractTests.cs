#if NET10_0
using HomeAssistantX.Energy;
using HomeAssistantX.Tests.Infrastructure;

namespace HomeAssistantX.Tests;

public sealed class EnergyLivePowerContractTests
{
    [Theory]
    [InlineData("""
        {"type":"grid","stat_energy_from":"sensor.import_energy","stat_rate":"sensor.import_power"},
        {"type":"grid","stat_energy_to":"sensor.export_energy","stat_rate":"sensor.export_power"}
        """)]
    [InlineData("""
        {"type":"grid","flow_from":[{"stat_energy_from":"sensor.import_energy"}],
         "flow_to":[{"stat_energy_to":"sensor.export_energy"}],
         "power":[{"stat_rate":"sensor.import_power"},{"stat_rate":"sensor.export_power"}]}
        """)]
    public async Task HouseMeterAndSignedSourceFlowsUseCurrentWatts(string gridSources)
    {
        using var server = new TestHomeAssistantServer
        {
            EnergyPreferencesResponseJson = $$$"""
                {"energy_sources":[
                    {"type":"home","stat_energy_to":"sensor.home_energy","stat_rate":"sensor.home_power"},
                    {{{gridSources}}},
                    {"type":"solar","stat_energy_from":"sensor.pv_energy","stat_rate":"sensor.pv_power"},
                    {"type":"battery","stat_energy_from":"sensor.battery_out","stat_energy_to":"sensor.battery_in",
                     "stat_rate":"sensor.energy_battery_power","power_config":{"stat_rate_inverted":"sensor.battery_raw"}},
                    {"type":"water","stat_rate":"sensor.flow"}
                ],"device_consumption":[]}
                """
        };
        const string flows = """
            {"entity_id":"sensor.import_power","state":"0.4","attributes":{"unit_of_measurement":"kW"}},
            {"entity_id":"sensor.export_power","state":"-100","attributes":{"unit_of_measurement":"W"}},
            {"entity_id":"sensor.pv_power","state":"300","attributes":{"unit_of_measurement":"W"}},
            {"entity_id":"sensor.energy_battery_power","state":"-50","attributes":{"unit_of_measurement":"W"}}
            """;
        server.SetStates("[" + flows + """
            ,{"entity_id":"sensor.home_power","state":"600","attributes":{"unit_of_measurement":"W"},
              "last_reported":"2026-03-01T10:01:00Z","last_updated":"2026-03-01T10:00:00Z"},
             {"entity_id":"sensor.battery_raw","state":"50","attributes":{"unit_of_measurement":"W"}}]
            """);
        using var client = TestClientFactory.Create(server);

        var measured = await client.Energy.GetLivePowerSummaryAsync();
        Assert.Equal(600d, measured.HomeConsumptionWatts);
        Assert.Equal(HomeAssistantEnergyHomePowerBasis.HomeMeter, measured.HomeConsumptionBasis);
        Assert.Equal(400d, measured.GridImportWatts);
        Assert.Equal(100d, measured.GridExportWatts);
        Assert.Equal(300d, measured.SolarGenerationWatts);
        Assert.Equal(0d, measured.BatteryDischargeWatts);
        Assert.Equal(50d, measured.BatteryChargeWatts);
        Assert.DoesNotContain(measured.Sources, source => source.Type == "water");
        var home = Assert.Single(measured.Sources, source => source.Type == "home");
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 10, 1, 0, TimeSpan.Zero), home.Reading.LastReported);

        server.SetStates("[" + flows + "]");
        var calculated = await client.Energy.GetLivePowerSummaryAsync();
        Assert.Equal(550d, calculated.HomeConsumptionWatts);
        Assert.Equal(HomeAssistantEnergyHomePowerBasis.ConfiguredSourceBalance, calculated.HomeConsumptionBasis);

        server.SetStates("""[{"entity_id":"sensor.pv_power","state":"2","attributes":{"unit_of_measurement":"kWh"}}]""");
        var incomplete = await client.Energy.GetLivePowerSummaryAsync();
        Assert.Null(incomplete.HomeConsumptionWatts);
        Assert.Null(incomplete.SolarGenerationWatts);
        Assert.Equal(HomeAssistantEnergyPowerReadingStatus.UnsupportedUnit,
            Assert.Single(incomplete.Sources, source => source.Type == "solar").Reading.Status);
    }

    [Fact]
    public async Task SplitMetersPreserveSimultaneousDirectionsAndUseTheirNetForHomeLoad()
    {
        using var server = new TestHomeAssistantServer
        {
            EnergyPreferencesResponseJson = """
                {"energy_sources":[
                    {"type":"grid","stat_energy_from":"sensor.import_energy","stat_energy_to":"sensor.export_energy",
                     "stat_rate":"sensor.grid_net","power_config":{"stat_rate_from":"sensor.grid_in","stat_rate_to":"sensor.grid_out"}},
                    {"type":"battery","stat_energy_from":"sensor.discharge_energy","stat_energy_to":"sensor.charge_energy",
                     "stat_rate":"sensor.battery_net","power_config":{"stat_rate_from":"sensor.battery_out","stat_rate_to":"sensor.battery_in"}}
                ],"device_consumption":[]}
                """
        };
        const string readings = """
            {"entity_id":"sensor.grid_net","state":"310","attributes":{"unit_of_measurement":"W"}},
            {"entity_id":"sensor.grid_in","state":"0.4","attributes":{"unit_of_measurement":"kW"}},
            {"entity_id":"sensor.battery_out","state":"80","attributes":{"unit_of_measurement":"W"}},
            {"entity_id":"sensor.battery_in","state":"20","attributes":{"unit_of_measurement":"W"}}
            """;
        server.SetStates("[" + readings + """
            ,{"entity_id":"sensor.grid_out","state":"100","attributes":{"unit_of_measurement":"W"}}]
            """);
        using var client = TestClientFactory.Create(server);

        var summary = await client.Energy.GetLivePowerSummaryAsync();
        Assert.Equal(400d, summary.GridImportWatts);
        Assert.Equal(100d, summary.GridExportWatts);
        Assert.Equal(80d, summary.BatteryDischargeWatts);
        Assert.Equal(20d, summary.BatteryChargeWatts);
        Assert.Equal(360d, summary.HomeConsumptionWatts);
        var grid = Assert.Single(summary.Sources, source => source.Type == "grid");
        Assert.Equal(310d, grid.Reading.Watts);
        Assert.Equal("sensor.grid_out", grid.ToReading!.EntityId);

        server.SetStates("[" + readings + "]");
        var partial = await client.Energy.GetLivePowerSummaryAsync();
        Assert.Equal(400d, partial.GridImportWatts);
        Assert.Null(partial.GridExportWatts);
        Assert.Null(partial.HomeConsumptionWatts);
    }

    [Fact]
    public async Task CountsEachMeasuredBranchOnceAndPromotesChildrenOfUnavailableMeters()
    {
        using var server = new TestHomeAssistantServer
        {
            EnergyPreferencesResponseJson = """
                {"energy_sources":[{"type":"home","stat_energy_to":"sensor.home_energy","stat_rate":"sensor.home_power"}],
                 "device_consumption":[
                    {"stat_consumption":"sensor.outlet_energy","included_in_stat":"sensor.strip_energy","stat_rate":"sensor.outlet_power"},
                    {"stat_consumption":"sensor.strip_energy","included_in_stat":"sensor.circuit_energy","stat_rate":"sensor.strip_power"},
                    {"stat_consumption":"sensor.circuit_energy","stat_rate":"sensor.circuit_power"},
                    {"stat_consumption":"sensor.alias_energy","stat_rate":"sensor.strip_power"},
                    {"stat_consumption":"sensor.room_energy","stat_rate":"sensor.room_power"},
                    {"stat_consumption":"sensor.appliance_energy","included_in_stat":"sensor.room_energy","stat_rate":"sensor.appliance_power"},
                    {"stat_consumption":"sensor.unconfigured_energy"}
                ]}
                """
        };
        server.SetStates("""
            [{"entity_id":"sensor.home_power","state":"950","attributes":{"unit_of_measurement":"W"}},
             {"entity_id":"sensor.circuit_power","state":"0.42","attributes":{"unit_of_measurement":"kW"}},
             {"entity_id":"sensor.strip_power","state":"120","attributes":{"unit_of_measurement":"W"}},
             {"entity_id":"sensor.outlet_power","state":"50","attributes":{"unit_of_measurement":"W"}},
             {"entity_id":"sensor.room_power","state":"unavailable","attributes":{"unit_of_measurement":"W"}},
             {"entity_id":"sensor.appliance_power","state":"1000","attributes":{"unit_of_measurement":"BTU/h","friendly_name":"Appliance"}}]
            """);
        using var client = TestClientFactory.Create(server);

        var summary = await client.Energy.GetLivePowerSummaryAsync();
        Assert.True(summary.DeviceHierarchyValid);
        Assert.Equal(713.07107d, summary.TrackedDeviceWatts!.Value, precision: 6);
        Assert.Equal(236.92893d, summary.UntrackedWatts!.Value, precision: 6);
        Assert.Equal(new[] { "sensor.circuit_energy", "sensor.appliance_energy" },
            summary.Devices.Where(device => device.CountedInTrackedPower).Select(device => device.StatisticId));
        var nested = Assert.Single(summary.Devices, device => device.StatisticId == "sensor.outlet_energy");
        Assert.Equal("sensor.strip_energy", nested.UpstreamStatisticId);
        Assert.Equal(50d, nested.Reading.Watts);
        Assert.Equal(HomeAssistantEnergyPowerReadingStatus.Unavailable,
            Assert.Single(summary.Devices, device => device.StatisticId == "sensor.room_energy").Reading.Status);
        Assert.Equal("Appliance", Assert.Single(summary.Devices, device => device.StatisticId == "sensor.appliance_energy").Name);
        Assert.Null(server.GetLastWebSocketCommand("energy/save_prefs"));
    }

    [Theory]
    [InlineData("sensor.missing_energy")]
    [InlineData("sensor.device_energy")]
    public async Task InvalidUpstreamGraphLeavesTheIndividualReadingAvailable(string parent)
    {
        using var server = new TestHomeAssistantServer
        {
            EnergyPreferencesResponseJson = $$"""
                {"energy_sources":[],"device_consumption":[{
                  "stat_consumption":"sensor.device_energy","stat_rate":"sensor.device_power","included_in_stat":"{{parent}}"}]}
                """
        };
        server.SetStates("""[{"entity_id":"sensor.device_power","state":"50","attributes":{"unit_of_measurement":"W"}}]""");
        using var client = TestClientFactory.Create(server);

        var summary = await client.Energy.GetLivePowerSummaryAsync();
        Assert.False(summary.DeviceHierarchyValid);
        Assert.Null(summary.TrackedDeviceWatts);
        Assert.Null(summary.UntrackedWatts);
        var device = Assert.Single(summary.Devices);
        Assert.False(device.CountedInTrackedPower);
        Assert.Equal(50d, device.Reading.Watts);
    }
}
#endif

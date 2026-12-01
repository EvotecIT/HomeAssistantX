using System.ComponentModel;
using HomeAssistantX.Energy;
using HomeAssistantX.Recorder;
using ModelContextProtocol.Server;

namespace HomeAssistantX.Mcp;

[McpServerToolType]
public sealed class HomeAssistantMcpEnergyTools
{
    [McpServerTool(Name = "get_home_energy", ReadOnly = true), Description("Read the Energy dashboard sources, device hierarchy, and Home Assistant validation warnings.")]
    public static async Task<object> GetEnergy(HomeAssistantClient client, CancellationToken cancellationToken)
    {
        var preferences = await client.Energy.GetConfiguredOrEmptyPreferencesAsync(cancellationToken);
        var validation = await client.Energy.ValidateAsync(cancellationToken);
        var info = await client.Energy.GetInfoAsync(cancellationToken);
        return new
        {
            preferences.EnergySources,
            preferences.DeviceConsumption,
            DeviceConsumptionWater = preferences.DeviceConsumptionWater.ValueKind == System.Text.Json.JsonValueKind.Undefined
                ? (System.Text.Json.JsonElement?)null : preferences.DeviceConsumptionWater,
            info.CostSensors,
            Validation = validation
        };
    }

    [McpServerTool(Name = "get_home_live_power", ReadOnly = true), Description("Summarize current whole-home, grid, solar, battery and device power in watts from Energy dashboard meters. The device subtotal excludes readings already included in live upstream meters. Call for current watts or top measured loads, not historical kWh.")]
    public static async Task<object> GetLivePower(
        HomeAssistantClient client,
        CancellationToken cancellationToken,
        [Description("Maximum device meters to display, from 1 to 100. The totals always use all configured meters.")] int maxDevices = 25)
    {
        if (maxDevices is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDevices), "Choose between 1 and 100 device meters.");
        }
        var summary = await client.Energy.GetLivePowerSummaryAsync(cancellationToken);
        return new
        {
            summary.ObservedAt,
            summary.HomeConsumptionWatts,
            summary.HomeConsumptionBasis,
            summary.GridImportWatts,
            summary.GridExportWatts,
            summary.SolarGenerationWatts,
            summary.BatteryDischargeWatts,
            summary.BatteryChargeWatts,
            summary.TrackedDeviceWatts,
            summary.UntrackedWatts,
            summary.DeviceHierarchyValid,
            summary.Sources,
            TotalDeviceMeters = summary.Devices.Count,
            ReportingDeviceMeters = summary.Devices.Count(device => device.Reading.Watts.HasValue),
            Devices = summary.Devices.OrderByDescending(device => device.Reading.Watts.HasValue)
                .ThenByDescending(device => device.Reading.Watts).Take(maxDevices).ToArray()
        };
    }

    [McpServerTool(Name = "preview_home_energy_edit", ReadOnly = true), Description("Preview Energy source edits, device meter edits and removals. Returns proposed collections, Recorder findings on edited sources, and the revision needed to apply. Uses no save.")]
    public static Task<HomeAssistantEnergyEditPreview> PreviewEdit(
        HomeAssistantClient client,
        [Description("Sources supports grid, solar, battery and water. Set type and a fields object with native Energy keys such as stat_energy_from, stat_energy_to, stat_rate, name or power_config. Set matchStatisticId to edit an existing source, or omit it to add one. Omitted fields are retained and null clears optional ones. DeviceRemovals uses statisticId, water and reparentChildren. Devices upserts electricity meters and Gas replaces the sole gas source.")] HomeAssistantEnergyEdit edit,
        CancellationToken cancellationToken) => HomeAssistantMcpConfiguration.RunAsync(() => client.Energy.PreviewEditAsync(edit, cancellationToken));

    [McpServerTool(Name = "apply_home_energy_edit", Destructive = true, Idempotent = false), Description("Apply a previously previewed Energy edit with its revision and read back the saved configuration and Core validation. Can remove dashboard device entries. Requires local write opt-in and a Home Assistant administrator token.")]
    public static async Task<object> ApplyEdit(
        HomeAssistantClient client,
        HomeAssistantMcpAccess access,
        [Description("The same Energy changes reviewed in preview.")] HomeAssistantEnergyEdit edit,
        [Description("Energy revision returned by preview_home_energy_edit.")] string expectedRevision,
        CancellationToken cancellationToken)
    {
        access.RequireChanges();
        var result = await HomeAssistantMcpConfiguration.RunAsync(() =>
            client.Energy.ApplyEditAsync(edit, expectedRevision, cancellationToken));
        return new { result.Changed, result.Validation };
    }

    [McpServerTool(Name = "get_home_statistic_metadata", ReadOnly = true), Description("Read Recorder units and whether selected statistics have cumulative sums or averaged readings.")]
    public static Task<IReadOnlyList<HomeAssistantStatisticMetadata>> GetMetadata(
        HomeAssistantClient client,
        [Description("Between 1 and 25 exact statistic IDs.")] string[] statisticIds,
        CancellationToken cancellationToken)
    {
        ValidateIds(statisticIds);
        return client.Recorder.GetStatisticsMetadataAsync(statisticIds, cancellationToken);
    }

    [McpServerTool(Name = "get_home_statistics", ReadOnly = true), Description("Read bounded Recorder aggregates. Use Change for consumption or Mean for power. Provide explicit start and end times with UTC offsets.")]
    public static Task<IReadOnlyList<HomeAssistantStatisticSeries>> GetStatistics(
        HomeAssistantClient client,
        [Description("Between 1 and 25 exact statistic IDs.")] string[] statisticIds,
        DateTimeOffset startTime, DateTimeOffset endTime, HomeAssistantStatisticPeriod period,
        CancellationToken cancellationToken,
        HomeAssistantStatisticType[]? types = null)
    {
        ValidateIds(statisticIds);
        var hoursPerPeriod = period switch
        {
            HomeAssistantStatisticPeriod.FiveMinute => 1d / 12,
            HomeAssistantStatisticPeriod.Hour => 1,
            HomeAssistantStatisticPeriod.Day => 23,
            HomeAssistantStatisticPeriod.Week => 167,
            HomeAssistantStatisticPeriod.Month => 671,
            _ => throw new ArgumentOutOfRangeException(nameof(period))
        };
        var rows = Math.Ceiling((endTime - startTime).TotalHours / hoursPerPeriod) + 1;
        if (endTime <= startTime || rows * statisticIds.Length > 1_000)
        {
            throw new ArgumentException("Choose a positive interval and fewer than 1,000 statistic rows. Shorten the range or request fewer statistics.");
        }
        var query = new HomeAssistantStatisticsQuery(startTime, period, statisticIds)
        {
            EndTime = endTime,
            Types = types ?? new[] { HomeAssistantStatisticType.Change, HomeAssistantStatisticType.Mean }
        };
        return client.Recorder.GetStatisticsAsync(query, cancellationToken);
    }

    private static void ValidateIds(string[] statisticIds)
    {
        if (statisticIds is null || statisticIds.Length is < 1 or > 25)
        {
            throw new ArgumentException("Provide between 1 and 25 statistic IDs.", nameof(statisticIds));
        }
    }
}

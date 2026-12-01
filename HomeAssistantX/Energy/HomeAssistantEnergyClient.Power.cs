using System.Globalization;
using System.Text.Json;
using HomeAssistantX.Models;

namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    /// <summary>Reads configured Energy meters and one current state snapshot to summarize electrical power.</summary>
    public async Task<HomeAssistantEnergyPowerSummary> GetLivePowerSummaryAsync(CancellationToken cancellationToken = default)
    {
        var preferences = await GetConfiguredOrEmptyPreferencesAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = await _rest.GetStatesAsync(cancellationToken).ConfigureAwait(false);
        var observedAt = DateTimeOffset.UtcNow;
        var states = new Dictionary<string, HomeAssistantState>(StringComparer.Ordinal);
        foreach (var state in snapshot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            states[state.EntityId] = state;
        }

        var sources = new List<HomeAssistantEnergySourcePower>();
        foreach (var row in preferences.EnergySources.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var type = ReadString(row, "type");
            if (type is not ("home" or "grid" or "solar" or "battery"))
            {
                continue;
            }

            // Older Core releases return the grid power meters in a separate array.
            if (type == "grid" && row.TryGetProperty("power", out var legacyPower)
                && legacyPower.ValueKind == JsonValueKind.Array && legacyPower.GetArrayLength() > 0)
            {
                foreach (var meter in legacyPower.EnumerateArray())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    sources.Add(ReadSourcePower(meter, type, states));
                }
                continue;
            }
            sources.Add(ReadSourcePower(row, type, states));
        }

        var devices = new List<HomeAssistantEnergyDevicePower>();
        foreach (var row in preferences.DeviceConsumption.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var statisticId = ReadString(row, "stat_consumption")!;
            var powerId = ReadString(row, "stat_rate");
            devices.Add(new HomeAssistantEnergyDevicePower
            {
                StatisticId = statisticId,
                UpstreamStatisticId = ReadString(row, "included_in_stat"),
                Name = ReadName(row, states, powerId) ?? ReadName(row, states, statisticId),
                Reading = ReadPower(states, powerId, bidirectional: false)
            });
        }

        var summary = new HomeAssistantEnergyPowerSummary { ObservedAt = observedAt, Sources = sources, Devices = devices };
        SetSourcePower(summary, sources);
        summary.DeviceHierarchyValid = TryMarkTrackedDevices(devices, cancellationToken);
        if (summary.DeviceHierarchyValid)
        {
            summary.TrackedDeviceWatts = SumWatts(devices.Where(device => device.CountedInTrackedPower)
                .Select(device => device.Reading.Watts!.Value));
        }
        if (summary.HomeConsumptionWatts - summary.TrackedDeviceWatts is double residual && residual >= -1e-6)
        {
            summary.UntrackedWatts = Math.Max(0, residual);
        }
        return summary;
    }

    private static string? ReadString(JsonElement row, string property) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    private static string? ReadName(JsonElement row, IDictionary<string, HomeAssistantState> states, string? id)
    {
        var name = ReadString(row, "name");
        return name is null && id is not null && states.TryGetValue(id, out var state)
            && state.TryGetAttribute<string>("friendly_name", out var friendly) ? friendly : name;
    }

    private static HomeAssistantEnergyPowerReading ReadPower(
        IDictionary<string, HomeAssistantState> states, string? id, bool bidirectional)
    {
        var reading = new HomeAssistantEnergyPowerReading { EntityId = id };
        if (id is null)
        {
            return reading;
        }
        if (!states.TryGetValue(id, out var state))
        {
            reading.Status = HomeAssistantEnergyPowerReadingStatus.MissingEntity;
            return reading;
        }

        reading.LastReported = state.LastReported ?? state.LastUpdated;
        if (state.State is "unknown" or "unavailable")
        {
            reading.Status = HomeAssistantEnergyPowerReadingStatus.Unavailable;
            return reading;
        }
        state.TryGetAttribute<string>("unit_of_measurement", out var unit);
        double factor = unit switch
        {
            "mW" => 1e-3,
            "W" => 1,
            "kW" => 1e3,
            "MW" => 1e6,
            "GW" => 1e9,
            "TW" => 1e12,
            "BTU/h" => 0.29307107,
            _ => 0
        };
        if (factor == 0)
        {
            reading.Status = HomeAssistantEnergyPowerReadingStatus.UnsupportedUnit;
            return reading;
        }
        if (!double.TryParse(state.State, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !IsFinite(value * factor) || !bidirectional && value < 0)
        {
            reading.Status = HomeAssistantEnergyPowerReadingStatus.InvalidValue;
            return reading;
        }
        reading.Watts = value * factor;
        reading.Status = HomeAssistantEnergyPowerReadingStatus.Available;
        return reading;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}

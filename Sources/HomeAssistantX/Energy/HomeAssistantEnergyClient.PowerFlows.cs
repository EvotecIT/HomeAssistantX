using System.Text.Json;
using HomeAssistantX.Models;

namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    private static HomeAssistantEnergySourcePower ReadSourcePower(
        JsonElement row, string type, IDictionary<string, HomeAssistantState> states)
    {
        var power = row.ValueKind == JsonValueKind.Object && row.TryGetProperty("power_config", out var config)
            ? config : default;
        var id = ReadString(row, "stat_rate") ?? ReadString(power, "stat_rate");
        var bidirectional = type is "grid" or "battery";
        var result = new HomeAssistantEnergySourcePower
        {
            Type = type,
            Name = ReadName(row, states, id),
            Reading = ReadPower(states, id, bidirectional)
        };
        if (bidirectional && ReadString(power, "stat_rate_from") is { } from
            && ReadString(power, "stat_rate_to") is { } to)
        {
            result.FromReading = ReadPower(states, from, bidirectional: false);
            result.ToReading = ReadPower(states, to, bidirectional: false);
        }
        return result;
    }

    private static void SetSourcePower(HomeAssistantEnergyPowerSummary summary, List<HomeAssistantEnergySourcePower> sources)
    {
        var grid = sources.Where(source => source.Type == "grid").ToArray();
        var battery = sources.Where(source => source.Type == "battery").ToArray();
        summary.GridImportWatts = SumDirection(grid, fromSource: true);
        summary.GridExportWatts = SumDirection(grid, fromSource: false);
        summary.SolarGenerationWatts = SumNetPower(sources.Where(source => source.Type == "solar"));
        summary.BatteryDischargeWatts = SumDirection(battery, fromSource: true);
        summary.BatteryChargeWatts = SumDirection(battery, fromSource: false);

        var home = sources.Where(source => source.Type == "home").Take(2).ToArray();
        if (home.Length == 1 && home[0].Reading.Watts is { } measured)
        {
            summary.HomeConsumptionWatts = measured;
            summary.HomeConsumptionBasis = HomeAssistantEnergyHomePowerBasis.HomeMeter;
            return;
        }
        if (SumNetPower(sources.Where(source => source.Type != "home")) is double balance && balance >= -1e-6)
        {
            summary.HomeConsumptionWatts = Math.Max(0, balance);
            summary.HomeConsumptionBasis = HomeAssistantEnergyHomePowerBasis.ConfiguredSourceBalance;
        }
    }

    private static double? SumDirection(HomeAssistantEnergySourcePower[] sources, bool fromSource)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double sum = 0;
        foreach (var source in sources)
        {
            var split = fromSource ? source.FromReading : source.ToReading;
            if (!TryAddReading(split ?? source.Reading, seen, out var watts))
            {
                return null;
            }
            sum += split is not null ? watts : Math.Max(0, fromSource ? watts : -watts);
        }
        return sources.Length > 0 && IsFinite(sum) ? sum : null;
    }

    private static double? SumNetPower(IEnumerable<HomeAssistantEnergySourcePower> sources)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double sum = 0;
        foreach (var source in sources)
        {
            // Split meters can report in both directions. Use the same readings for the balance and flow totals.
            if (!TryAddReading(source.FromReading ?? source.Reading, seen, out var from))
            {
                return null;
            }
            sum += from;
            if (source.ToReading is { } toReading)
            {
                if (!TryAddReading(toReading, seen, out var to))
                {
                    return null;
                }
                sum -= to;
            }
        }
        return seen.Count > 0 && IsFinite(sum) ? sum : null;
    }

    private static bool TryAddReading(HomeAssistantEnergyPowerReading reading, HashSet<string> seen, out double watts)
    {
        watts = reading.Watts.GetValueOrDefault();
        return reading.Watts.HasValue && seen.Add(reading.EntityId!);
    }

    private static double? SumWatts(IEnumerable<double> readings)
    {
        using var values = readings.GetEnumerator();
        if (!values.MoveNext())
        {
            return null;
        }
        double sum = values.Current;
        while (values.MoveNext())
        {
            sum += values.Current;
        }
        return IsFinite(sum) ? sum : null;
    }
}

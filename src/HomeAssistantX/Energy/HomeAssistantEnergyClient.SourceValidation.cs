using System.Text.Json.Nodes;
using HomeAssistantX.Exceptions;

namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    private static IEnumerable<SourceStatistic> GetSourceStatistics(JsonObject row)
    {
        var water = Read(row, "type") == "water";
        if (Read(row, "stat_energy_from") is { } from)
        {
            yield return new SourceStatistic(from, water ? "volume" : "energy", true);
        }
        if (Read(row, "stat_energy_to") is { } to)
        {
            yield return new SourceStatistic(to, "energy", true);
        }
        foreach (var rate in ReadPowerStatistics(row))
        {
            yield return new SourceStatistic(rate, water ? "volume_flow_rate" : "power", false);
        }
        foreach (var cost in new[] { Read(row, "stat_cost"), Read(row, "stat_compensation") }.OfType<string>())
        {
            yield return new SourceStatistic(cost, null, true);
        }
    }

    private async Task<IReadOnlyList<HomeAssistantEnergyPreviewIssue>> ValidateSourceStatisticsAsync(
        IReadOnlyList<SourceStatistic> statistics, CancellationToken cancellationToken)
    {
        if (statistics.Count == 0)
        {
            return Array.Empty<HomeAssistantEnergyPreviewIssue>();
        }

        var ids = statistics.Select(statistic => statistic.Id).Distinct(StringComparer.Ordinal).ToArray();
        var metadata = await _recorder.GetStatisticsMetadataAsync(ids, cancellationToken).ConfigureAwait(false);
        var byId = metadata.ToDictionary(item => item.StatisticId, StringComparer.Ordinal);
        var issues = new List<HomeAssistantEnergyPreviewIssue>();
        foreach (var statistic in statistics)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!byId.TryGetValue(statistic.Id, out var item))
            {
                issues.Add(new HomeAssistantEnergyPreviewIssue(statistic.Id, "metadata_missing",
                    "Recorder has no metadata for this statistic yet.", false));
                continue;
            }

            if (statistic.Total ? !item.HasSum : !item.HasMean)
            {
                var required = statistic.Total ? "cumulative sum" : "mean";
                issues.Add(new HomeAssistantEnergyPreviewIssue(statistic.Id, "aggregation_mismatch",
                    $"Recorder does not provide the required {required}.", true));
            }

            if (statistic.UnitClass is { } expectedClass)
            {
                if (item.UnitClass is null)
                {
                    issues.Add(new HomeAssistantEnergyPreviewIssue(statistic.Id, "unit_class_missing",
                        $"Recorder does not identify this statistic's unit class as {expectedClass}.", false));
                }
                else if (item.UnitClass != expectedClass)
                {
                    issues.Add(new HomeAssistantEnergyPreviewIssue(statistic.Id, "unit_class_mismatch",
                        $"Expected the {expectedClass} unit class, but Recorder reported {item.UnitClass}.", true));
                }
            }
        }

        return issues.AsReadOnly();
    }

    private readonly struct SourceStatistic
    {
        public SourceStatistic(string id, string? unitClass, bool total)
        {
            Id = id;
            UnitClass = unitClass;
            Total = total;
        }

        public string Id { get; }
        public string? UnitClass { get; }
        public bool Total { get; }
    }
}

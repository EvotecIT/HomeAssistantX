using System.Text.Json.Nodes;
using HomeAssistantX.Exceptions;

namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    private static IReadOnlyList<HomeAssistantEnergyDeviceRemoval> ValidateDeviceRemovals(
        HomeAssistantEnergyEdit edit, CancellationToken cancellationToken)
    {
        var targets = new HashSet<(string Id, bool Water)>();
        foreach (var removal in edit.DeviceRemovals)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (removal is null)
            {
                throw new ArgumentException("Supply an exact device removal target.");
            }
            ValidateStatistic(removal.StatisticId, nameof(removal.StatisticId));
            if (!targets.Add((removal.StatisticId, removal.Water))
                || !removal.Water && edit.Devices.Any(device => device is not null
                    && (device.StatisticId == removal.StatisticId || device.ReplacesStatisticId == removal.StatisticId)))
            {
                throw new ArgumentException("A device removal cannot also edit or remove the same entry in that collection.");
            }
        }
        return edit.DeviceRemovals;
    }

    private static void ApplyDeviceRemovals(
        JsonArray rows, IReadOnlyList<HomeAssistantEnergyDeviceRemoval> removals, CancellationToken cancellationToken)
    {
        if (removals.Count == 0)
        {
            return;
        }

        var index = IndexDevices(rows);
        var removalById = removals.ToDictionary(removal => removal.StatisticId, StringComparer.Ordinal);
        foreach (var target in removalById.Keys)
        {
            if (!index.ContainsKey(target))
            {
                throw new HomeAssistantConfigurationEditException($"{target} is not in the selected Energy device collection.");
            }
        }

        var reparented = new List<string>();
        foreach (var entry in index)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parent = Read(entry.Value, "included_in_stat");
            if (removalById.ContainsKey(entry.Key) || parent is null || !removalById.ContainsKey(parent))
            {
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal) { entry.Key };
            while (parent is not null && removalById.TryGetValue(parent, out var removal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!removal.ReparentChildren)
                {
                    throw new HomeAssistantConfigurationEditException(
                        $"{parent} still has a retained child. Reassign the child or opt in to reparenting.");
                }
                if (!seen.Add(parent))
                {
                    throw new HomeAssistantConfigurationEditException("The removed Energy devices contain an upstream cycle.");
                }
                parent = Read(index[parent], "included_in_stat");
            }
            SetOptional(entry.Value, "included_in_stat", parent);
            reparented.Add(entry.Key);
        }

        foreach (var target in removalById.Keys)
        {
            rows.Remove(index[target]);
            index.Remove(target);
        }
        ValidateDeviceHierarchy(index, reparented, cancellationToken);
    }
}

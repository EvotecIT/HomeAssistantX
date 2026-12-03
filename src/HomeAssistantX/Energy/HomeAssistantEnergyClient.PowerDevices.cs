namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    private static bool TryMarkTrackedDevices(List<HomeAssistantEnergyDevicePower> devices, CancellationToken cancellationToken)
    {
        var byId = new Dictionary<string, HomeAssistantEnergyDevicePower>(StringComparer.Ordinal);
        foreach (var device in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (byId.ContainsKey(device.StatisticId))
            {
                return false;
            }
            byId.Add(device.StatisticId, device);
        }

        var childrenByParent = new Dictionary<string, List<HomeAssistantEnergyDevicePower>>(StringComparer.Ordinal);
        var queue = new Queue<(HomeAssistantEnergyDevicePower Device, string? MeasuredAncestor)>();
        foreach (var device in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parent = device.UpstreamStatisticId;
            if (parent is null)
            {
                queue.Enqueue((device, null));
                continue;
            }
            if (!byId.ContainsKey(parent))
            {
                return false;
            }
            if (!childrenByParent.TryGetValue(parent, out var children))
            {
                children = new List<HomeAssistantEnergyDevicePower>();
                childrenByParent.Add(parent, children);
            }
            children.Add(device);
        }

        int visited = 0;
        var frontier = new List<HomeAssistantEnergyDevicePower>();
        var coveredSensors = new HashSet<string>(StringComparer.Ordinal);
        while (queue.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (device, ancestor) = queue.Dequeue();
            visited++;
            if (device.Reading.Watts.HasValue)
            {
                if (ancestor is null)
                {
                    frontier.Add(device);
                    ancestor = device.Reading.EntityId;
                }
                else if (ancestor != device.Reading.EntityId)
                {
                    // This sensor is already included even if another row refers to it as a top-level device.
                    coveredSensors.Add(device.Reading.EntityId!);
                }
            }
            if (childrenByParent.TryGetValue(device.StatisticId, out var children))
            {
                foreach (var child in children)
                {
                    queue.Enqueue((child, ancestor));
                }
            }
        }
        if (visited != devices.Count)
        {
            return false;
        }
        foreach (var device in frontier)
        {
            cancellationToken.ThrowIfCancellationRequested();
            device.CountedInTrackedPower = coveredSensors.Add(device.Reading.EntityId!);
        }
        return true;
    }
}

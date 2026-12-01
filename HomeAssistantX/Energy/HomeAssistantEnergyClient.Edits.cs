using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Recorder;

namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    private readonly SemaphoreSlim _editLock = new(1, 1);

    /// <summary>Plans an edit against the current dashboard without saving it.</summary>
    public async Task<HomeAssistantEnergyEditPreview> PreviewEditAsync(
        HomeAssistantEnergyEdit edit, CancellationToken cancellationToken = default)
    {
        var current = await GetPreferencesAsync(cancellationToken).ConfigureAwait(false);
        var update = CreateUpdate(current, edit, cancellationToken);
        return new HomeAssistantEnergyEditPreview(GetRevision(current, update), update);
    }

    /// <summary>Rechecks the revision, saves affected collections, then reads and validates the result.</summary>
    public async Task<HomeAssistantEnergyEditResult> ApplyEditAsync(
        HomeAssistantEnergyEdit edit, string expectedRevision, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(expectedRevision))
        {
            throw new ArgumentException("Supply the revision returned by preview.", nameof(expectedRevision));
        }

        await _editLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var before = await GetPreferencesAsync(cancellationToken).ConfigureAwait(false);
            var update = CreateUpdate(before, edit, cancellationToken);
            if (!string.Equals(GetRevision(before, update), expectedRevision, StringComparison.Ordinal))
            {
                throw new HomeAssistantConfigurationEditException("Energy preferences or the edit changed after preview. Preview the edit again.");
            }

            var changed = !Matches(before, update);
            if (changed)
            {
                await SavePreferencesAsync(update, cancellationToken).ConfigureAwait(false);
            }

            var saved = changed ? await GetPreferencesAsync(cancellationToken).ConfigureAwait(false) : before;
            if (!Matches(saved, update))
            {
                throw new HomeAssistantConfigurationEditException("Home Assistant's saved Energy preferences differ from the requested edit. Read the dashboard before retrying.");
            }

            var validation = await ValidateAsync(cancellationToken).ConfigureAwait(false);
            return new HomeAssistantEnergyEditResult(saved, validation, changed);
        }
        finally
        {
            _editLock.Release();
        }
    }

    private static bool Matches(HomeAssistantEnergyPreferences current, HomeAssistantEnergyPreferencesUpdate update) =>
        (!update.EnergySources.HasValue || JsonElement.DeepEquals(current.EnergySources, update.EnergySources.Value))
        && (!update.DeviceConsumption.HasValue || JsonElement.DeepEquals(current.DeviceConsumption, update.DeviceConsumption.Value));

    private static string GetRevision(HomeAssistantEnergyPreferences current, HomeAssistantEnergyPreferencesUpdate update)
    {
        using var sha = SHA256.Create();
        var input = JsonSerializer.Serialize(new
        {
            current.EnergySources,
            current.DeviceConsumption,
            Water = current.DeviceConsumptionWater.ValueKind == JsonValueKind.Undefined
                ? (JsonElement?)null : current.DeviceConsumptionWater,
            update
        });
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(input))).Replace("-", string.Empty);
    }

    private static HomeAssistantEnergyPreferencesUpdate CreateUpdate(
        HomeAssistantEnergyPreferences current, HomeAssistantEnergyEdit edit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (edit?.Devices is null || edit.Devices.Count == 0 && edit.Gas is null)
        {
            throw new ArgumentException("Supply at least one device or gas edit.", nameof(edit));
        }

        var update = new HomeAssistantEnergyPreferencesUpdate();
        if (edit.Devices.Count > 0)
        {
            var rows = JsonNode.Parse(current.DeviceConsumption.GetRawText())!.AsArray();
            ApplyDeviceEdits(rows, edit.Devices, cancellationToken);
            update.DeviceConsumption = JsonSerializer.SerializeToElement(rows);
        }

        if (edit.Gas is { } gas)
        {
            ValidateStatistic(gas.StatisticId, nameof(gas.StatisticId));
            ValidateEntity(gas.UnitPriceEntityId, nameof(gas.UnitPriceEntityId));
            if (gas.UnitPriceEntityId is not null && gas.StatisticId.IndexOf(':') >= 0)
            {
                throw new ArgumentException("Home Assistant requires a sensor entity to calculate gas cost from a unit price.");
            }
            if (gas.StatisticId == gas.UnitPriceEntityId)
            {
                throw new ArgumentException("Gas usage and unit price must use different entities.");
            }

            var sources = JsonNode.Parse(current.EnergySources.GetRawText())!.AsArray();
            var matches = sources.OfType<JsonObject>().Where(row => Read(row, "type") == "gas").ToArray();
            if (matches.Length != 1)
            {
                throw new HomeAssistantConfigurationEditException("A gas edit requires exactly one existing gas source.");
            }

            var source = matches[0];
            source["stat_energy_from"] = gas.StatisticId;
            source["stat_cost"] = null;
            source["entity_energy_price"] = gas.UnitPriceEntityId;
            source["number_energy_price"] = null;
            update.EnergySources = JsonSerializer.SerializeToElement(sources);
        }

        return update;
    }

    private static void ApplyDeviceEdits(
        JsonArray rows, IReadOnlyList<HomeAssistantEnergyDeviceEdit> edits, CancellationToken cancellationToken)
    {
        var index = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var row in rows.OfType<JsonObject>())
        {
            var id = Read(row, "stat_consumption")!;
            if (index.ContainsKey(id))
            {
                throw new HomeAssistantConfigurationEditException("Energy preferences contain duplicate device statistics.");
            }
            index.Add(id, row);
        }

        var edited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edit in edits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edit is null || edit.ClearPower && edit.PowerEntityId is not null
                || edit.ClearUpstream && edit.UpstreamStatisticId is not null)
            {
                throw new ArgumentException("Supply consistent device changes.");
            }

            ValidateStatistic(edit.StatisticId, nameof(edit.StatisticId));
            ValidateEntity(edit.PowerEntityId, nameof(edit.PowerEntityId));
            if (edit.UpstreamStatisticId is { } parent)
            {
                ValidateStatistic(parent, nameof(edit.UpstreamStatisticId));
            }

            if (!edited.Add(edit.StatisticId) || edit.PowerEntityId == edit.StatisticId)
            {
                throw new ArgumentException("Device edits must select distinct statistics and separate power and energy entities.");
            }

            var previousId = edit.ReplacesStatisticId ?? edit.StatisticId;
            if (previousId != edit.StatisticId)
            {
                ValidateStatistic(previousId, nameof(edit.ReplacesStatisticId));
                if (edited.Contains(previousId) || !index.ContainsKey(previousId) || index.ContainsKey(edit.StatisticId))
                {
                    throw new HomeAssistantConfigurationEditException("The device replacement conflicts with an existing or edited statistic.");
                }
            }

            if (!index.TryGetValue(previousId, out var item))
            {
                item = new JsonObject();
                rows.Add(item);
            }

            item["stat_consumption"] = edit.StatisticId;
            if (edit.PowerEntityId is not null || edit.ClearPower)
            {
                SetOptional(item, "stat_rate", edit.PowerEntityId);
            }
            if (edit.UpstreamStatisticId is not null || edit.ClearUpstream)
            {
                SetOptional(item, "included_in_stat", edit.UpstreamStatisticId);
            }
            if (edit.Name is { } name)
            {
                SetOptional(item, "name", string.IsNullOrWhiteSpace(name) ? null : name);
            }

            if (previousId != edit.StatisticId)
            {
                index.Remove(previousId);
                foreach (var child in index.Values.Where(row => Read(row, "included_in_stat") == previousId))
                {
                    child["included_in_stat"] = edit.StatisticId;
                }
            }
            index[edit.StatisticId] = item;
        }

        foreach (var id in edited)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { id };
            var row = index[id];
            while (Read(row, "included_in_stat") is { } parent)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seen.Add(parent) || !index.TryGetValue(parent, out row!))
                {
                    throw new HomeAssistantConfigurationEditException("An Energy device hierarchy has a cycle or its upstream meter is missing.");
                }
            }
        }
    }

    private static string? Read(JsonObject row, string key) =>
        row[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static void SetOptional(JsonObject row, string key, string? value)
    {
        if (value is null)
        {
            row.Remove(key);
        }
        else
        {
            row[key] = value;
        }
    }

    private static void ValidateStatistic(string id, string parameter)
    {
        if (!HomeAssistantStatisticIdentifier.TryNormalize(id, out var normalized) || normalized != id)
        {
            throw new ArgumentException("Use an exact Home Assistant statistic ID.", parameter);
        }
    }

    private static void ValidateEntity(string? id, string parameter)
    {
        if (id is not null)
        {
            ValidateStatistic(id, parameter);
            if (id.IndexOf('.') < 0)
            {
                throw new ArgumentException("Use an exact Home Assistant entity ID.", parameter);
            }
        }
    }
}

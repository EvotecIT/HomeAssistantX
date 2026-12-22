using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Protocol;
using HomeAssistantX.Recorder;

namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    private readonly SemaphoreSlim _editLock = new(1, 1);

    /// <summary>Plans an edit against the current dashboard without saving it.</summary>
    public async Task<HomeAssistantEnergyEditPreview> PreviewEditAsync(
        HomeAssistantEnergyEdit edit, CancellationToken cancellationToken = default)
    {
        var current = await GetConfiguredOrEmptyPreferencesAsync(cancellationToken).ConfigureAwait(false);
        var (update, statistics) = CreateUpdate(current, edit, cancellationToken);
        var issues = await ValidateSourceStatisticsAsync(statistics, cancellationToken).ConfigureAwait(false);
        return new HomeAssistantEnergyEditPreview(GetRevision(current, update), update, issues);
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
            var before = await GetConfiguredOrEmptyPreferencesAsync(cancellationToken).ConfigureAwait(false);
            var (update, statistics) = CreateUpdate(before, edit, cancellationToken);
            RequireRevision(before, update, expectedRevision);

            var issues = await ValidateSourceStatisticsAsync(statistics, cancellationToken).ConfigureAwait(false);
            var blocking = issues.FirstOrDefault(issue => issue.IsBlocking);
            if (blocking is not null)
            {
                throw new HomeAssistantConfigurationEditException($"{blocking.StatisticId}: {blocking.Message}");
            }

            var changed = !Matches(before, update);
            if (changed)
            {
                if (statistics.Count > 0)
                {
                    // The Recorder request creates another opportunity for a separate client to edit preferences.
                    var latest = await GetConfiguredOrEmptyPreferencesAsync(cancellationToken).ConfigureAwait(false);
                    RequireRevision(latest, update, expectedRevision);
                }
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
        (!update.EnergySources.HasValue || SourcePreferencesMatch(current.EnergySources, update.EnergySources.Value))
        && (!update.DeviceConsumption.HasValue || JsonElement.DeepEquals(current.DeviceConsumption, update.DeviceConsumption.Value))
        && (!update.DeviceConsumptionWater.HasValue || JsonElement.DeepEquals(current.DeviceConsumptionWater, update.DeviceConsumptionWater.Value));

    private static string GetRevision(HomeAssistantEnergyPreferences current, HomeAssistantEnergyPreferencesUpdate update)
    {
        using var sha = SHA256.Create();
        var input = JsonSerializer.Serialize(new HomeAssistantEnergyRevisionInput
        {
            EnergySources = current.EnergySources,
            DeviceConsumption = current.DeviceConsumption,
            Water = current.DeviceConsumptionWater.ValueKind == JsonValueKind.Undefined
                ? (JsonElement?)null : current.DeviceConsumptionWater,
            Update = update
        }, HomeAssistantDefaultJsonContext.Default.HomeAssistantEnergyRevisionInput);
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(input))).Replace("-", string.Empty);
    }

    private static void RequireRevision(
        HomeAssistantEnergyPreferences current, HomeAssistantEnergyPreferencesUpdate update, string expectedRevision)
    {
        if (!string.Equals(GetRevision(current, update), expectedRevision, StringComparison.Ordinal))
        {
            throw new HomeAssistantConfigurationEditException("Energy preferences or the edit changed after preview. Preview the edit again.");
        }
    }

    /// <summary>Reads configured preferences or the empty starting point reported by an unconfigured Energy dashboard.</summary>
    internal async Task<HomeAssistantEnergyPreferences> GetConfiguredOrEmptyPreferencesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await GetPreferencesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HomeAssistantCommandException exception) when (exception.Code == "not_found")
        {
            var empty = JsonSerializer.SerializeToElement(new JsonArray(), HomeAssistantDefaultJsonContext.Default.JsonArray);
            return new HomeAssistantEnergyPreferences
            {
                EnergySources = empty,
                DeviceConsumption = empty,
                DeviceConsumptionWater = empty
            };
        }
    }

    private static (HomeAssistantEnergyPreferencesUpdate Update, IReadOnlyList<SourceStatistic> Statistics) CreateUpdate(
        HomeAssistantEnergyPreferences current, HomeAssistantEnergyEdit edit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (edit?.Devices is null || edit.Sources is null || edit.DeviceRemovals is null
            || edit.Devices.Count == 0 && edit.Sources.Count == 0 && edit.DeviceRemovals.Count == 0 && edit.Gas is null)
        {
            throw new ArgumentException("Supply at least one Energy source, device edit, or device removal.", nameof(edit));
        }

        var update = new HomeAssistantEnergyPreferencesUpdate();
        var removals = ValidateDeviceRemovals(edit, cancellationToken);
        var electricityRemovals = removals.Where(removal => !removal.Water).ToArray();
        var waterRemovals = removals.Where(removal => removal.Water).ToArray();
        if (edit.Devices.Count > 0 || electricityRemovals.Length > 0)
        {
            var rows = JsonNode.Parse(current.DeviceConsumption.GetRawText())!.AsArray();
            ApplyDeviceEdits(rows, edit.Devices, cancellationToken);
            ApplyDeviceRemovals(rows, electricityRemovals, cancellationToken);
            update.DeviceConsumption = JsonSerializer.SerializeToElement(rows, HomeAssistantDefaultJsonContext.Default.JsonArray);
        }

        if (waterRemovals.Length > 0)
        {
            var water = current.DeviceConsumptionWater.ValueKind == JsonValueKind.Array
                ? JsonNode.Parse(current.DeviceConsumptionWater.GetRawText())!.AsArray()
                : new JsonArray();
            ApplyDeviceRemovals(water, waterRemovals, cancellationToken);
            update.DeviceConsumptionWater = JsonSerializer.SerializeToElement(water, HomeAssistantDefaultJsonContext.Default.JsonArray);
        }

        IReadOnlyList<SourceStatistic> statistics = Array.Empty<SourceStatistic>();
        if (edit.Sources.Count > 0 || edit.Gas is not null)
        {
            var sources = JsonNode.Parse(current.EnergySources.GetRawText())!.AsArray();
            statistics = ApplySourceEdits(sources, edit.Sources, cancellationToken);
            if (edit.Gas is { } gas)
            {
                ApplyGasEdit(sources, gas);
            }
            update.EnergySources = JsonSerializer.SerializeToElement(sources, HomeAssistantDefaultJsonContext.Default.JsonArray);
        }

        return (update, statistics);
    }

    private static void ApplyGasEdit(JsonArray sources, HomeAssistantGasSourceEdit gas)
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
    }

    private static void ApplyDeviceEdits(
        JsonArray rows, IReadOnlyList<HomeAssistantEnergyDeviceEdit> edits, CancellationToken cancellationToken)
    {
        if (edits.Count == 0)
        {
            return;
        }

        var index = IndexDevices(rows);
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
                rows.Add((JsonNode)item);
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

        ValidateDeviceHierarchy(index, edited, cancellationToken);
    }

    private static Dictionary<string, JsonObject> IndexDevices(JsonArray rows)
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
        return index;
    }

    private static void ValidateDeviceHierarchy(
        Dictionary<string, JsonObject> index, IEnumerable<string> changed, CancellationToken cancellationToken)
    {
        foreach (var id in changed)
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

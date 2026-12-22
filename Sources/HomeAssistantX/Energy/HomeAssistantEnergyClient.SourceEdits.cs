using System.Text.Json;
using System.Text.Json.Nodes;
using HomeAssistantX.Exceptions;
using HomeAssistantX.Models;
using HomeAssistantX.Protocol;

namespace HomeAssistantX.Energy;

public sealed partial class HomeAssistantEnergyClient
{
    private static readonly string[] GridNullableFields =
    {
        "stat_energy_from", "stat_energy_to", "stat_cost", "stat_compensation",
        "entity_energy_price", "number_energy_price", "entity_energy_price_export", "number_energy_price_export"
    };

    private static readonly string[] WaterCostFields =
    {
        "stat_cost", "entity_energy_price", "number_energy_price"
    };

    private static readonly Dictionary<string, string[]> SourceFields = new(StringComparer.Ordinal)
    {
        ["grid"] = GridNullableFields.Concat(new[] { "power_config", "cost_adjustment_day" }).ToArray(),
        ["solar"] = new[] { "stat_energy_from", "config_entry_solar_forecast" },
        ["battery"] = new[] { "stat_energy_from", "stat_energy_to", "power_config", "stat_soc", "capacity" },
        ["water"] = WaterCostFields.Concat(new[] { "stat_energy_from" }).ToArray()
    };

    internal static IReadOnlyList<string> PowerConfigurationFields { get; } =
        Array.AsReadOnly(new[] { "stat_rate", "stat_rate_inverted", "stat_rate_from", "stat_rate_to" });

    internal static IEnumerable<string> EditableSourceFields =>
        SourceFields.Values.SelectMany(fields => fields).Concat(new[] { "name", "stat_rate" }).Distinct(StringComparer.Ordinal);

    internal static JsonValueKind GetSourceFieldKind(string name) => name switch
    {
        "cost_adjustment_day" or "number_energy_price" or "number_energy_price_export" or "capacity" => JsonValueKind.Number,
        "power_config" => JsonValueKind.Object,
        "config_entry_solar_forecast" => JsonValueKind.Array,
        _ => JsonValueKind.String
    };

    private static IReadOnlyList<SourceStatistic> ApplySourceEdits(
        JsonArray sources, IReadOnlyList<HomeAssistantEnergySourceEdit> edits, CancellationToken cancellationToken)
    {
        var existing = sources.OfType<JsonObject>().ToArray();
        var edited = new HashSet<JsonObject>();
        var targets = new List<(JsonObject Row, string Type, string[] Fields, JsonElement Patch)>();
        foreach (var edit in edits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edit?.Type is not { } type || !SourceFields.TryGetValue(type, out var fields))
            {
                throw new ArgumentException("Choose a grid, solar, battery, or water source type.");
            }

            var row = FindSourceToEdit(existing, type, edit.MatchStatisticId);
            if (!edited.Add(row))
            {
                throw new ArgumentException("Edit each Energy source at most once in a batch.");
            }

            targets.Add((row, type, fields, edit.Fields));
        }

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ApplySourceFields(target.Row, target.Type, target.Fields, target.Patch, cancellationToken);
            ValidateSource(target.Row, target.Type);
            if (target.Row.Parent is null)
            {
                sources.Add((JsonNode)target.Row);
            }
        }

        foreach (var target in targets)
        {
            var (row, type, _, _) = target;
            var peers = sources.OfType<JsonObject>().Where(other => other != row && Read(other, "type") == type);
            foreach (var field in new[] { "stat_energy_from", "stat_energy_to", "stat_rate" })
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Read(row, field) is { } id && peers.Any(other => Read(other, field) == id))
                {
                    throw new HomeAssistantConfigurationEditException($"{id} is already assigned as {field} on another {type} source.");
                }
            }

            var power = ReadPowerStatistics(row).ToArray();
            if (power.Length > 0 && peers.Any(other => ReadPowerStatistics(other).Intersect(power, StringComparer.Ordinal).Any()))
            {
                throw new HomeAssistantConfigurationEditException($"A power statistic is already assigned to another {type} source.");
            }
        }

        return targets.SelectMany(target => GetSourceStatistics(target.Row)).Distinct().ToArray();
    }

    private static JsonObject FindSourceToEdit(IReadOnlyList<JsonObject> sources, string type, string? match)
    {
        var sameType = sources.Where(row => Read(row, "type") == type);
        if (type == "grid" && sameType.Any(row => row.ContainsKey("flow_from") || row.ContainsKey("flow_to")))
        {
            throw new HomeAssistantConfigurationEditException("The grid uses legacy flow arrays. Scoped grid edits require unified grid preferences.");
        }
        if (match is null)
        {
            return new JsonObject { ["type"] = type };
        }

        ValidateStatistic(match, nameof(HomeAssistantEnergySourceEdit.MatchStatisticId));
        var matches = sameType.Where(row => Read(row, "stat_energy_from") == match || Read(row, "stat_energy_to") == match
            || Read(row, "stat_rate") == match || ReadPowerStatistics(row).Contains(match, StringComparer.Ordinal)).Take(2).ToArray();
        if (matches.Length != 1)
        {
            throw new HomeAssistantConfigurationEditException($"Expected one {type} source matching {match}.");
        }

        return matches[0];
    }

    private static void ApplySourceFields(
        JsonObject row, string type, string[] allowed, JsonElement fields, CancellationToken cancellationToken)
    {
        var payload = HomeAssistantJson.FreezeValue(fields, nameof(fields), "Energy source fields", cancellationToken);
        if (payload.ValueKind != JsonValueKind.Object || !payload.EnumerateObject().Any()
            || HomeAssistantJson.HasDuplicateProperties(payload, cancellationToken))
        {
            throw new ArgumentException("Supply a nonempty Energy source field object without duplicate properties.");
        }

        var hasRateEdit = payload.TryGetProperty("stat_rate", out var rate);
        if (payload.TryGetProperty("power_config", out var power))
        {
            if (power.ValueKind != JsonValueKind.Null && hasRateEdit && rate.ValueKind != JsonValueKind.Null)
            {
                throw new ArgumentException("Supply either stat_rate or power_config.");
            }
            if (row.ContainsKey("power_config") || power.ValueKind != JsonValueKind.Null)
            {
                row.Remove("stat_rate");
            }
        }
        else if (hasRateEdit && row.ContainsKey("power_config"))
        {
            throw new ArgumentException("Clear power_config explicitly before editing its derived stat_rate.");
        }

        foreach (var property in payload.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = property.Name;
            if (name != "name" && name != "stat_rate" && !allowed.Contains(name, StringComparer.Ordinal))
            {
                throw new ArgumentException($"{name} is not editable on a {type} source.");
            }
            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                row.Remove(name);
                continue;
            }

            ValidateSourceField(name, property.Value);
            row[name] = JsonNode.Parse(property.Value.GetRawText());
        }

        var defaults = type == "grid" ? GridNullableFields
            : type == "water" ? WaterCostFields
            : Array.Empty<string>();
        foreach (var field in defaults.Where(field => !row.ContainsKey(field)))
        {
            row[field] = null;
        }
        if (type == "grid" && !row.ContainsKey("cost_adjustment_day"))
        {
            row["cost_adjustment_day"] = 0;
        }
    }

    private static void ValidateSourceField(string name, JsonElement value)
    {
        switch (GetSourceFieldKind(name))
        {
            case JsonValueKind.Number:
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var amount)
                    || double.IsNaN(amount) || double.IsInfinity(amount) || name == "capacity" && amount <= 0)
                {
                    throw new ArgumentException($"{name} requires a finite number. Battery capacity must be positive.");
                }
                return;
            case JsonValueKind.Object:
                ValidatePowerConfiguration(value);
                return;
            case JsonValueKind.Array:
                if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(id =>
                    id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString())))
                {
                    throw new ArgumentException("Solar forecast configuration requires a list of configuration entry IDs.");
                }
                return;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException($"{name} requires a string.");
        }
        if (name == "stat_soc" || name.StartsWith("entity_energy_price", StringComparison.Ordinal))
        {
            ValidateEntity(value.GetString(), name);
        }
        else if (name != "name")
        {
            ValidateStatistic(value.GetString()!, name);
        }
    }

    private static void ValidatePowerConfiguration(JsonElement power)
    {
        if (power.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(power.EnumerateObject().Select(field => field.Name), StringComparer.Ordinal);
            if (keys.SetEquals(new[] { "stat_rate" }) || keys.SetEquals(new[] { "stat_rate_inverted" })
                || keys.SetEquals(new[] { "stat_rate_from", "stat_rate_to" }))
            {
                var ids = power.EnumerateObject().Select(field => field.Value.ValueKind == JsonValueKind.String
                    ? field.Value.GetString() : null).ToArray();
                if (ids.All(id => id is not null) && ids.Distinct(StringComparer.Ordinal).Count() == ids.Length)
                {
                    foreach (var id in ids)
                    {
                        ValidateEntity(id, "power_config");
                    }
                    return;
                }
            }
        }
        throw new ArgumentException("Power configuration requires one direct or inverted rate, or two distinct direction entities.");
    }

    private static void ValidateSource(JsonObject row, string type)
    {
        var from = Read(row, "stat_energy_from");
        var to = Read(row, "stat_energy_to");
        if (type == "grid" ? from is null && to is null && !ReadPowerStatistics(row).Any()
            : from is null || type == "battery" && to is null)
        {
            throw new ArgumentException($"The {type} source is missing a required meter or power statistic.");
        }
        if (from is not null && from == to)
        {
            throw new ArgumentException("Opposite energy directions require different statistics.");
        }

        if (type is "grid" or "water")
        {
            ValidateSourcePrice(row, from, "stat_cost", "entity_energy_price", "number_energy_price");
        }
        if (type == "grid")
        {
            ValidateSourcePrice(row, to, "stat_compensation", "entity_energy_price_export", "number_energy_price_export");
        }
    }

    private static void ValidateSourcePrice(JsonObject row, string? meter, string costField, string entityPriceField, string numericPriceField)
    {
        var cost = Read(row, costField);
        var entityPrice = Read(row, entityPriceField);
        var hasNumericPrice = row[numericPriceField] is not null;
        if (entityPrice is not null && hasNumericPrice)
        {
            throw new ArgumentException("Choose either an entity unit price or a fixed unit price for each direction.");
        }
        if (meter is null ? cost is not null || entityPrice is not null || hasNumericPrice : meter == cost || meter == entityPrice)
        {
            throw new ArgumentException("Cost and price tracking require a distinct usage statistic for the same direction.");
        }
        if (meter?.IndexOf(':') >= 0 && cost is null && (entityPrice is not null || hasNumericPrice))
        {
            throw new ArgumentException($"External statistics require {costField} for cost tracking.");
        }
    }

    private static IEnumerable<string> ReadPowerStatistics(JsonObject row)
    {
        if (row["power_config"] is JsonObject power)
        {
            return PowerConfigurationFields
                .Select(field => Read(power, field)).OfType<string>();
        }
        return Read(row, "stat_rate") is { } rate ? new[] { rate } : Array.Empty<string>();
    }

    private static bool SourcePreferencesMatch(JsonElement current, JsonElement update)
    {
        var saved = JsonNode.Parse(current.GetRawText())!.AsArray();
        foreach (var row in saved.OfType<JsonObject>())
        {
            if (Read(row, "type") is "grid" or "battery" && row["power_config"] is JsonObject power)
            {
                var rate = Read(row, "stat_rate");
                if (Read(power, "stat_rate") is { } direct)
                {
                    if (rate != direct)
                    {
                        return false;
                    }
                }
                else if (!HomeAssistantEntityId.TryNormalize(rate, out var canonical) || canonical != rate
                    || !canonical.StartsWith("sensor.", StringComparison.Ordinal)
                    || ReadPowerStatistics(row).Contains(rate!, StringComparer.Ordinal))
                {
                    return false;
                }
            }
        }

        if (JsonElement.DeepEquals(current, update))
        {
            return true;
        }
        NormalizeSourceReadback(saved);
        var proposed = JsonNode.Parse(update.GetRawText())!.AsArray();
        NormalizeSourceReadback(proposed);
        return JsonNode.DeepEquals(saved, proposed);
    }

    private static void NormalizeSourceReadback(JsonArray rows)
    {
        foreach (var row in rows.OfType<JsonObject>())
        {
            var type = Read(row, "type");
            if (type is "grid" or "battery" && row["power_config"] is JsonObject)
            {
                // Core derives stat_rate from the explicit power configuration.
                row.Remove("stat_rate");
            }
            if (type == "grid")
            {
                foreach (var field in GridNullableFields.Where(field => row[field] is null))
                {
                    row.Remove(field);
                }
            }
        }
    }
}

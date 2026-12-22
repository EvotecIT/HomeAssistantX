using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace HomeAssistantX.Models;

/// <summary>A provider-neutral representation of a raw Home Assistant entity state.</summary>
public sealed class HomeAssistantState
{
    private Dictionary<string, JsonElement> _attributes = new(StringComparer.Ordinal);

    [JsonPropertyName("entity_id")]
    public string EntityId { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;

    [JsonPropertyName("attributes")]
    [JsonConverter(typeof(HomeAssistantAttributeDictionaryConverter))]
    public Dictionary<string, JsonElement> Attributes
    {
        get => _attributes;
        set => _attributes = value ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    }

    [JsonPropertyName("last_changed")]
    public DateTimeOffset? LastChanged { get; set; }

    [JsonPropertyName("last_reported")]
    public DateTimeOffset? LastReported { get; set; }

    [JsonPropertyName("last_updated")]
    public DateTimeOffset? LastUpdated { get; set; }

    [JsonPropertyName("context")]
    public HomeAssistantContext? Context { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalData { get; set; } = new(StringComparer.Ordinal);

    [JsonIgnore]
    public string Domain
    {
        get
        {
            if (string.IsNullOrEmpty(EntityId)) return string.Empty;
            var separator = EntityId.IndexOf('.');
            return separator <= 0 ? string.Empty : EntityId.Substring(0, separator);
        }
    }

    /// <summary>
    /// Reads an attribute as <typeparamref name="T"/>. Common value types and built-in models work everywhere; for
    /// your own types in Native AOT and trimmed applications, use the overload that takes a <see cref="JsonTypeInfo{T}"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Reflection-based serialization is disabled and no metadata is available for <typeparamref name="T"/>.
    /// </exception>
    public bool TryGetAttribute<T>(string name, out T? value)
        => TryGetAttribute(
            name,
            Protocol.HomeAssistantJson.GetTypeInfo<T>(Protocol.HomeAssistantJson.RawSerializerOptions),
            out value);

    /// <summary>Reads an attribute with caller-supplied metadata.</summary>
    public bool TryGetAttribute<T>(string name, JsonTypeInfo<T> typeInfo, out T? value)
    {
        if (typeInfo is null)
        {
            throw new ArgumentNullException(nameof(typeInfo));
        }

        if (HomeAssistantAttributeReader.TryGetValue(Attributes, name, out var raw))
        {
            try
            {
                value = raw.Deserialize(typeInfo);
                return true;
            }
            catch (JsonException)
            {
            }
            catch (NotSupportedException)
            {
            }
        }

        value = default;
        return false;
    }
}

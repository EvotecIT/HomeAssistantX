using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HomeAssistantX.Protocol;

/// <summary>
/// Writes caller-supplied payload values when reflection-based serialization is unavailable. Types with generated
/// metadata use it; other dictionaries and sequences are written by shape, matching the reflection serializer.
/// Anything else fails with an explanation instead of being written incompletely.
/// </summary>
internal sealed class HomeAssistantPayloadConverter : JsonConverter<object>
{
    private const int DefaultMaximumDepth = 64;
    private readonly CancellationToken _cancellationToken;

    internal HomeAssistantPayloadConverter(CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken;
    }

    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => JsonElement.ParseValue(ref reader);

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (writer.CurrentDepth >= (options.MaxDepth == 0 ? DefaultMaximumDepth : options.MaxDepth))
        {
            throw new JsonException("The payload is nested too deeply or contains a cycle.");
        }

        var type = value.GetType();
        if (type == typeof(object))
        {
            writer.WriteStartObject();
            writer.WriteEndObject();
            return;
        }

        if (value is JsonNode node)
        {
            node.WriteTo(writer, options);
            return;
        }

        if (options.TryGetTypeInfo(type, out var typeInfo))
        {
            JsonSerializer.Serialize(writer, value, typeInfo);
            return;
        }

        // A type-level converter can write a different shape, so it must not be replaced by the generic one.
        if (type.IsDefined(typeof(JsonConverterAttribute), inherit: false))
        {
            throw CreateUnsupportedException(type);
        }

        switch (value)
        {
            case IEnumerable<KeyValuePair<string, object?>> properties:
                writer.WriteStartObject();
                foreach (var property in properties)
                {
                    WriteProperty(writer, property.Key, property.Value, options);
                }

                writer.WriteEndObject();
                break;
            case IDictionary dictionary:
                writer.WriteStartObject();
                foreach (DictionaryEntry entry in dictionary)
                {
                    WriteProperty(
                        writer,
                        entry.Key as string ?? throw CreateUnsupportedException(type),
                        entry.Value,
                        options);
                }

                writer.WriteEndObject();
                break;
            case IEnumerable items:
                writer.WriteStartArray();
                foreach (var item in items)
                {
                    WriteValue(writer, item, options);
                }

                writer.WriteEndArray();
                break;
            default:
                throw CreateUnsupportedException(type);
        }
    }

    internal static NotSupportedException CreateUnsupportedException(Type type)
        => new(
            "No JSON metadata is available for '" + type + "' because reflection-based serialization is disabled, "
            + "as it is in Native AOT and trimmed applications. Use a JsonTypeInfo overload, or pass a JsonElement "
            + "created with JsonSerializer.SerializeToElement and your own JsonSerializerContext.");

    private void WriteProperty(Utf8JsonWriter writer, string name, object? value, JsonSerializerOptions options)
    {
        writer.WritePropertyName(name);
        WriteValue(writer, value, options);
    }

    private void WriteValue(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        Write(writer, value, options);
    }
}

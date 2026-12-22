using System.Collections;
using System.Collections.ObjectModel;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HomeAssistantX.Energy;
using HomeAssistantX.Models;
using HomeAssistantX.Protocol;
using HomeAssistantX.Services;
using HomeAssistantX.Tests.Infrastructure;

namespace HomeAssistantX.Tests;

/// <summary>Covers the metadata Native AOT and trimmed applications rely on when reflection is unavailable.</summary>
public sealed partial class GeneratedJsonContractTests
{
    private static readonly JsonSerializerOptions Generated = HomeAssistantJson.CreateSerializerOptions(allowReflection: false);
    private static readonly JsonSerializerOptions Reflection = HomeAssistantJson.CreateSerializerOptions(allowReflection: true);

    [Fact]
    public void EveryWireModelHasGeneratedMetadata()
    {
        var missing = WireModels()
            .Where(type => HomeAssistantJsonContext.Default.GetTypeInfo(type) is null)
            .Select(type => type.FullName);

        Assert.Empty(missing);
    }

#if NET
    [Fact]
    public void ResponseValidationMatchesTheDeclaredCollectionNullability()
    {
        var nullability = new NullabilityInfoContext();
        var checkedProperties = 0;
        foreach (var type in WireModels())
        {
            var generated = Generated.GetTypeInfo(type).Properties
                .Where(property => property.Get is not null && property.Set is not null)
                .ToDictionary(property => ((MemberInfo)property.AttributeProvider!).Name, StringComparer.Ordinal);
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (property.SetMethod?.IsPublic != true
                    || !HomeAssistantJson.IsCollectionType(property.PropertyType)
                    || type.IsDefined(typeof(JsonConverterAttribute)))
                {
                    continue;
                }

                var declared = nullability.Create(property);
                var entry = declared.ElementType ?? declared.GenericTypeArguments[^1];
                var name = type.Name + "." + property.Name;
                Assert.True(generated.TryGetValue(property.Name, out var metadata), name + " is not validated.");
                Assert.True((declared.WriteState == NullabilityState.Nullable) == metadata!.IsSetNullable, name);
                Assert.True(
                    (entry.WriteState == NullabilityState.Nullable && !entry.Type.IsValueType)
                        == HomeAssistantJson.AllowsNullEntries(type, metadata)
                    || IsRequestOnly(type),
                    name + " entries");
                checkedProperties++;
            }
        }

        Assert.True(checkedProperties > 20);
    }

    // These are only written, so the response validator never sees their nullable object values.
    private static bool IsRequestOnly(Type type)
        => type.Name.EndsWith("Request", StringComparison.Ordinal) || type.Name.EndsWith("Update", StringComparison.Ordinal);
#endif

    public static TheoryData<string, object?> Payloads()
    {
        var timestamp = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(1));
        return new TheoryData<string, object?>
        {
            { "null", null },
            { "scalars", new Dictionary<string, object?> { ["s"] = "a\u00e9<\"", ["i"] = 1, ["l"] = 2L, ["d"] = 1.5, ["f"] = 0.1f, ["m"] = 2.50m, ["b"] = true, ["n"] = null, ["c"] = 'x', ["y"] = (byte)3 } },
            { "dates", new Dictionary<string, object?> { ["o"] = timestamp, ["t"] = timestamp.UtcDateTime, ["span"] = TimeSpan.FromSeconds(90), ["g"] = Guid.Empty, ["u"] = new Uri("https://home.example.net/a b") } },
            { "nested", new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { ["b"] = new object?[] { 1, "two", null, new List<object?> { 3 } } } } },
            { "lists", new object[] { new[] { 1, 2 }, new List<string> { "a" }, new HashSet<string> { "b" }, new Queue<int>(new[] { 4 }), new byte[] { 1, 2 }, new ArrayList { 1, "x" } } },
            { "lazy", new Dictionary<string, object?> { ["v"] = new[] { 3, 1, 2 }.Where(value => value > 1) } },
            { "read-only", new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?> { ["v"] = new ReadOnlyCollection<string>(new[] { "x", "y" }) }) },
            { "typed values", new Dictionary<string, object?> { ["v"] = new Dictionary<string, int> { ["a"] = 1 }, ["s"] = new SortedDictionary<string, string> { ["b"] = "c" } } },
            { "custom dictionary", new PropertyBag() },
            { "node", new Dictionary<string, object?> { ["v"] = new JsonObject { ["a"] = new JsonArray(1, "b", null), ["c"] = JsonValue.Create(true) } } },
            { "element", new Dictionary<string, object?> { ["v"] = JsonDocument.Parse("{\"a\":[1.0,null]}").RootElement } },
            { "empty object", new Dictionary<string, object?> { ["v"] = new object() } },
            { "target", new Dictionary<string, object?> { ["target"] = HomeAssistantTarget.ForEntity("light.kitchen") } }
        };
    }

    [Theory]
    [MemberData(nameof(Payloads))]
    public void PayloadsAreWrittenIdenticallyWithoutReflection(string name, object? payload)
    {
        Assert.NotNull(name);
        Assert.Equal(Write(payload, Reflection), Write(payload, Generated));
    }

    [Fact]
    public void EnergyRevisionsKeepTheirHashedContent()
    {
        using var document = JsonDocument.Parse("[{\"type\":\"grid\",\"name\":\"\\u00e9<\"}]");
        var update = new HomeAssistantEnergyPreferencesUpdate { EnergySources = document.RootElement };
        foreach (var water in new JsonElement?[] { null, document.RootElement })
        {
            var expected = JsonSerializer.Serialize(new
            {
                EnergySources = document.RootElement,
                DeviceConsumption = document.RootElement,
                Water = water,
                update
            });

            Assert.Equal(expected, JsonSerializer.Serialize(
                new HomeAssistantEnergyRevisionInput
                {
                    EnergySources = document.RootElement,
                    DeviceConsumption = document.RootElement,
                    Water = water,
                    Update = update
                },
                HomeAssistantDefaultJsonContext.Default.HomeAssistantEnergyRevisionInput));
        }
    }

    [Fact]
    public void ValuesWithoutMetadataFailInsteadOfBeingWrittenDifferently()
    {
        Assert.Equal("{\"v\":{\"Level\":7}}", Write(Wrap(new CustomValue { Level = 7 }), Reflection));
        foreach (var value in new object[] { new CustomValue(), DayOfWeek.Monday, new ConvertedList() })
        {
            var exception = Assert.Throws<NotSupportedException>(() => Write(Wrap(value), Generated));
            Assert.Contains(value.GetType().Name, exception.Message);
        }
    }

    [Fact]
    public void CyclicPayloadsAreRejectedWithoutReflection()
    {
        var generated = new Dictionary<string, object?>();
        generated["self"] = generated;
        var written = new PropertyBag();
        written.Values["self"] = written;

        Assert.Throws<JsonException>(() => Write(generated, Generated));
        Assert.Throws<JsonException>(() => Write(written, Generated));
    }

    [Fact]
    public void PayloadTraversalObservesCancellationWithoutReflection()
    {
        using var cancellation = new CancellationTokenSource();
        IEnumerable<object> Values()
        {
            yield return 1;
            cancellation.Cancel();
            yield return 2;
            throw new InvalidOperationException("The traversal continued after cancellation.");
        }

        Assert.ThrowsAny<OperationCanceledException>(() => Write(Wrap(Values()), Generated, cancellation.Token));
    }

    [Fact]
    public async Task CallersCanSupplyMetadataForTheirOwnTypes()
    {
        using var server = new TestHomeAssistantServer();
        using var client = TestClientFactory.Create(server);
        var status = await client.Rest.SendAsync(HttpMethod.Get, "api/", null, CallerJsonContext.Default.CallerStatus);
        Assert.Equal("API running.", status.Message);

        var state = new HomeAssistantState
        {
            Attributes = { ["custom"] = JsonDocument.Parse("{\"Level\":4}").RootElement }
        };
        Assert.True(state.TryGetAttribute("custom", CallerJsonContext.Default.CustomValue, out var value));
        Assert.Equal(4, value!.Level);
        Assert.False(state.TryGetAttribute("missing", CallerJsonContext.Default.CustomValue, out _));
    }

    private static IEnumerable<Type> WireModels()
        => typeof(HomeAssistantClient).Assembly.GetTypes().Where(type =>
            type.IsPublic
            && type.GetProperties().Any(property => property.IsDefined(typeof(JsonPropertyNameAttribute), inherit: true)));

    private static Dictionary<string, object?> Wrap(object value) => new() { ["v"] = value };

    private static string Write(object? value, JsonSerializerOptions source, CancellationToken cancellationToken = default)
    {
        var options = HomeAssistantJson.CreateCancellationAwareOptions(source, cancellationToken);
        return Encoding.UTF8.GetString(
            JsonSerializer.SerializeToUtf8Bytes(value, HomeAssistantJson.GetTypeInfo<object?>(options)));
    }

    internal sealed class CustomValue
    {
        public int Level { get; set; }
    }

    internal sealed class CallerStatus
    {
        [JsonPropertyName("message")]
        public string? Message { get; set; }
    }

    [JsonSerializable(typeof(CustomValue))]
    [JsonSerializable(typeof(CallerStatus))]
    internal sealed partial class CallerJsonContext : JsonSerializerContext
    {
    }

    /// <summary>Implements only the read-only interface, like payload types applications define themselves.</summary>
    private sealed class PropertyBag : IReadOnlyDictionary<string, object?>
    {
        public Dictionary<string, object?> Values { get; } = new() { ["a"] = 1, ["b"] = "two" };

        public object? this[string key] => Values[key];

        IEnumerable<string> IReadOnlyDictionary<string, object?>.Keys => Values.Keys;

        IEnumerable<object?> IReadOnlyDictionary<string, object?>.Values => Values.Values;

        public int Count => Values.Count;

        public bool ContainsKey(string key) => Values.ContainsKey(key);

        public bool TryGetValue(string key, out object? value) => Values.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => Values.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [JsonConverter(typeof(ConvertedListConverter))]
    private sealed class ConvertedList : List<int>
    {
    }

    private sealed class ConvertedListConverter : JsonConverter<ConvertedList>
    {
        public override ConvertedList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, ConvertedList value, JsonSerializerOptions options)
            => writer.WriteStringValue("converted");
    }
}

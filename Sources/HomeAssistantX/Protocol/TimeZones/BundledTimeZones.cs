using System.IO.Compression;

namespace HomeAssistantX.Protocol;

/// <summary>Reads the IANA offset table and CLDR Windows aliases generated at development time.</summary>
internal static class BundledTimeZones
{
    private static readonly (
        IReadOnlyDictionary<string, BundledTimeZone> Iana,
        IReadOnlyDictionary<string, BundledTimeZone> Windows) Zones = Load();

    internal static BundledTimeZone? FindIana(string id)
        => Zones.Iana.TryGetValue(id, out var zone) ? zone : null;

    internal static BundledTimeZone? FindWindowsFallback(string id)
        => Zones.Windows.TryGetValue(id, out var zone) ? zone : null;

    private static (
        IReadOnlyDictionary<string, BundledTimeZone> Iana,
        IReadOnlyDictionary<string, BundledTimeZone> Windows) Load()
    {
        using var resource = typeof(BundledTimeZones).Assembly.GetManifestResourceStream(
            "HomeAssistantX.Protocol.TimeZones.TimeZoneData.bin.gz")
            ?? throw new InvalidOperationException("The bundled time-zone table is missing.");
        using var stream = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "HAT1")
        {
            throw new InvalidDataException("The bundled time-zone table has an unsupported format.");
        }

        var cycleStart = reader.ReadInt64();
        var cycleEnd = reader.ReadInt64();
        var histories = new BundledTimeZone[reader.ReadInt32()];
        for (var i = 0; i < histories.Length; i++)
        {
            var initial = reader.ReadInt32();
            var transitions = new long[reader.ReadInt32()];
            var offsets = new int[transitions.Length + 1];
            offsets[0] = initial;
            for (var transition = 0; transition < transitions.Length; transition++)
            {
                transitions[transition] = reader.ReadInt64();
                offsets[transition + 1] = reader.ReadInt32();
            }
            histories[i] = new BundledTimeZone(transitions, offsets, cycleStart, cycleEnd);
        }

        return (ReadMapping(reader, histories), ReadMapping(reader, histories));
    }

    private static Dictionary<string, BundledTimeZone> ReadMapping(
        BinaryReader reader, BundledTimeZone[] histories)
    {
        var count = reader.ReadInt32();
        var zones = new Dictionary<string, BundledTimeZone>(count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            zones.Add(name, histories[reader.ReadInt32()]);
        }
        return zones;
    }
}

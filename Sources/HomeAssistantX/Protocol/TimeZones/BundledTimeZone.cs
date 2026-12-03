namespace HomeAssistantX.Protocol;

/// <summary>UTC offset history and wall-time resolution for one bundled zone.</summary>
internal sealed class BundledTimeZone(
    long[] transitions,
    int[] offsets,
    long cycleStart,
    long cycleEnd)
{
    // The generator checks this bound for all offsets, including historical offsets.
    private const int MaximumOffsetSeconds = 24 * 60 * 60;

    internal DateTime ToLocalDateTime(DateTimeOffset instant)
    {
        var offset = GetOffset(instant.ToUnixTimeSeconds(), out _);
        return DateTime.SpecifyKind(instant.UtcDateTime.AddSeconds(offset), DateTimeKind.Unspecified);
    }

    internal DateTimeOffset ResolveBoundary(DateTime localBoundary)
    {
        localBoundary = DateTime.SpecifyKind(localBoundary, DateTimeKind.Unspecified);
        var wallSeconds = new DateTimeOffset(localBoundary, TimeSpan.Zero).ToUnixTimeSeconds();
        var utc = wallSeconds - MaximumOffsetSeconds;
        var lastCandidate = wallSeconds + MaximumOffsetSeconds;
        var offset = GetOffset(utc, out var end);
        var gapShift = 0;
        var gapOffset = 0;

        while (true)
        {
            var candidate = wallSeconds - offset;
            if (candidate >= utc && candidate < end)
            {
                // Intervals are scanned in UTC order, so a repeated wall time takes the earlier instant.
                return WithOffset(localBoundary, offset);
            }

            if (end > lastCandidate)
            {
                break;
            }

            utc = end;
            var nextOffset = GetOffset(utc, out end);
            if (wallSeconds >= utc + offset && wallSeconds < utc + nextOffset)
            {
                gapShift = nextOffset - offset;
                gapOffset = nextOffset;
            }
            offset = nextOffset;
        }

        if (gapShift > 0)
        {
            // A skipped wall time advances by the offset change, matching Home Assistant's fold=0 instant.
            return WithOffset(localBoundary.AddSeconds(gapShift), gapOffset);
        }

        throw new InvalidOperationException("The bundled time zone did not cover the calendar boundary.");
    }

    private int GetOffset(long utcSeconds, out long end)
    {
        var shift = 0L;
        if (utcSeconds >= cycleEnd)
        {
            var cycleLength = cycleEnd - cycleStart;
            shift = (utcSeconds - cycleStart) / cycleLength * cycleLength;
            utcSeconds -= shift;
        }

        var index = Array.BinarySearch(transitions, utcSeconds);
        var next = index >= 0 ? index + 1 : ~index;
        end = (next < transitions.Length ? transitions[next] : cycleEnd) + shift;
        return offsets[next];
    }

    // DateTimeOffset stores whole-minute offsets. Preserve the local clock reading when truncating historical seconds.
    private static DateTimeOffset WithOffset(DateTime local, int offsetSeconds)
    {
        const int maximumOffsetMinutes = 14 * 60;
        var minutes = offsetSeconds / 60;
        if (minutes is < -maximumOffsetMinutes or > maximumOffsetMinutes)
        {
            throw new InvalidOperationException("The time-zone offset is out of range for DateTimeOffset.");
        }
        return new DateTimeOffset(local, TimeSpan.FromMinutes(minutes));
    }
}

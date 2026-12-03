using HomeAssistantX.Exceptions;
using NodaTime;
using NodaTime.TimeZones;

namespace HomeAssistantX.Protocol;

internal enum HomeAssistantCalendarPeriod
{
    Day,
    Week,
    Month
}

internal static class HomeAssistantCalendarTime
{
    private static readonly IReadOnlyDictionary<string, string> IanaTimeZoneIds =
        TzdbDateTimeZoneSource.Default.CanonicalIdMap.ToDictionary(
            entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase);

    internal static HomeAssistantCalendarZone RequireTimeZone(
        string? timeZoneId,
        string purpose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (CancellationAwareString.IsNullOrWhiteSpace(timeZoneId, cancellationToken))
            throw new HomeAssistantProtocolException($"Home Assistant did not provide the time zone required to validate {purpose}.");
        if (timeZoneId!.Length > 255)
            throw new HomeAssistantProtocolException($"Home Assistant provided an unsupported time zone for {purpose}.");

        var zone = FindTimeZone(timeZoneId);
        cancellationToken.ThrowIfCancellationRequested();
        return zone
            ?? throw new HomeAssistantProtocolException($"Home Assistant provided an unsupported time zone for {purpose}.");
    }

    private static HomeAssistantCalendarZone? FindTimeZone(string timeZoneId)
    {
        if (IanaTimeZoneIds.TryGetValue(timeZoneId, out var ianaId))
        {
            return new HomeAssistantCalendarZone(DateTimeZoneProviders.Tzdb[ianaId]);
        }

        try
        {
            return new HomeAssistantCalendarZone(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));
        }
        catch (TimeZoneNotFoundException)
        {
            var systemZone = TimeZoneInfo.GetSystemTimeZones().FirstOrDefault(
                zone => string.Equals(zone.Id, timeZoneId, StringComparison.OrdinalIgnoreCase));
            if (systemZone is not null)
            {
                return new HomeAssistantCalendarZone(systemZone);
            }

            // Older hosts may only resolve their native time-zone identifiers.
            var mappedId = TzdbDateTimeZoneSource.Default.WindowsToTzdbIds.FirstOrDefault(
                entry => string.Equals(entry.Key, timeZoneId, StringComparison.OrdinalIgnoreCase)).Value;
            return mappedId is null ? null : new HomeAssistantCalendarZone(DateTimeZoneProviders.Tzdb[mappedId]);
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }

    internal static bool IsBoundary(
        DateTimeOffset value,
        HomeAssistantCalendarZone homeTimeZone,
        HomeAssistantCalendarPeriod period)
        => value.Ticks % TimeSpan.TicksPerMillisecond == 0
            && IsBoundary(value.ToUnixTimeMilliseconds(), homeTimeZone, period);

    internal static bool IsBoundary(
        long unixMilliseconds,
        HomeAssistantCalendarZone homeTimeZone,
        HomeAssistantCalendarPeriod period)
    {
        var instant = DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds);
        var local = ToLocalDateTime(instant, homeTimeZone);
        if (period == HomeAssistantCalendarPeriod.Week && local.DayOfWeek != DayOfWeek.Monday
            || period == HomeAssistantCalendarPeriod.Month && local.Day != 1)
        {
            return false;
        }

        var localMidnight = new DateTime(
            local.Year, local.Month, local.Day, 0, 0, 0, DateTimeKind.Unspecified);
        return ResolveBoundary(localMidnight, homeTimeZone).ToUnixTimeMilliseconds() == unixMilliseconds;
    }

    internal static DateTimeOffset ResolveBoundary(DateTime localBoundary, HomeAssistantCalendarZone homeTimeZone)
    {
        if (homeTimeZone.IanaZone is not null)
        {
            var local = LocalDateTime.FromDateTime(DateTime.SpecifyKind(localBoundary, DateTimeKind.Unspecified));
            return homeTimeZone.IanaZone.AtLeniently(local).ToDateTimeOffset();
        }

        var systemZone = homeTimeZone.SystemZone!;
        TimeSpan offset;
        if (systemZone.IsInvalidTime(localBoundary))
        {
            // Home Assistant uses Python zoneinfo fold=0 semantics. For a local time in a
            // forward gap, that means the offset immediately before the transition and
            // therefore normalizes the requested midnight to the first valid local time.
            offset = systemZone.GetUtcOffset(localBoundary.AddTicks(-1));
        }
        else
        {
            offset = systemZone.IsAmbiguousTime(localBoundary)
                ? systemZone.GetAmbiguousTimeOffsets(localBoundary).Max()
                : systemZone.GetUtcOffset(localBoundary);
        }
        return new DateTimeOffset(localBoundary, offset);
    }

    internal static DateTimeOffset GetContainingBoundary(
        DateTimeOffset value,
        HomeAssistantCalendarZone homeTimeZone,
        HomeAssistantCalendarPeriod period)
    {
        var local = ToLocalDateTime(value, homeTimeZone);
        var localBoundary = new DateTime(
            local.Year,
            local.Month,
            period == HomeAssistantCalendarPeriod.Month ? 1 : local.Day,
            0,
            0,
            0,
            DateTimeKind.Unspecified);
        if (period == HomeAssistantCalendarPeriod.Week)
        {
            var daysSinceMonday = ((int)local.DayOfWeek + 6) % 7;
            localBoundary = localBoundary.AddDays(-daysSinceMonday);
        }

        return ResolveBoundary(localBoundary, homeTimeZone);
    }

    internal static DateTime ToLocalDateTime(DateTimeOffset value, HomeAssistantCalendarZone homeTimeZone)
    {
        if (homeTimeZone.IanaZone is not null)
            return Instant.FromDateTimeOffset(value).InZone(homeTimeZone.IanaZone).LocalDateTime.ToDateTimeUnspecified();
        return TimeZoneInfo.ConvertTime(value, homeTimeZone.SystemZone!).DateTime;
    }
}

internal sealed class HomeAssistantCalendarZone
{
    internal HomeAssistantCalendarZone(DateTimeZone ianaZone) => IanaZone = ianaZone;

    internal HomeAssistantCalendarZone(TimeZoneInfo systemZone) => SystemZone = systemZone;

    internal TimeZoneInfo? SystemZone { get; }

    internal DateTimeZone? IanaZone { get; }
}

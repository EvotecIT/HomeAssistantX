using HomeAssistantX.Protocol;

namespace HomeAssistantX.Tests;

public sealed class CalendarTimeTests
{
    [Theory]
    [InlineData("europe/warsaw", 2)]
    [InlineData("eastern standard time", -4)]
    public void CalendarBoundariesAcceptTimeZoneIdentifiersWithDifferentCasing(string timeZone, int offsetHours)
    {
        var midnight = new DateTime(2026, 8, 26);
        var zone = HomeAssistantCalendarTime.RequireTimeZone(timeZone, "the calendar boundary");
        var actual = HomeAssistantCalendarTime.ResolveBoundary(midnight, zone);

        Assert.Equal(midnight, actual.DateTime);
        Assert.Equal(TimeSpan.FromHours(offsetHours), actual.Offset);
    }

    [Theory]
    [InlineData("America/Havana", 2026, 3, 8, 1, -240)] // Skipped midnight.
    [InlineData("America/Havana", 2026, 11, 1, 0, -240)] // Earlier occurrence of midnight.
    [InlineData("Pacific/Kwajalein", 1969, 9, 30, 0, 660)] // Start of a 47-hour local day.
    [InlineData("Europe/Amsterdam", 1890, 1, 1, 0, 17)] // Historical seconds truncate in DateTimeOffset.
    [InlineData("US/Eastern", 2501, 7, 5, 0, -240)] // IANA alias and a recurring rule after the stored cycle.
    public void CalendarBoundariesFollowIanaRules(
        string timeZone, int year, int month, int day, int expectedHour, int offsetMinutes)
    {
        var midnight = new DateTime(year, month, day);
        var zone = HomeAssistantCalendarTime.RequireTimeZone(timeZone, "the calendar boundary");
        var boundary = HomeAssistantCalendarTime.ResolveBoundary(midnight, zone);

        Assert.Equal(midnight.AddHours(expectedHour), boundary.DateTime);
        Assert.Equal(TimeSpan.FromMinutes(offsetMinutes), boundary.Offset);
    }
}

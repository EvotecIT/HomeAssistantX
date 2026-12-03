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
}

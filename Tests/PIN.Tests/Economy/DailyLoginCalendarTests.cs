using System;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.Economy;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>BUG-0155: today's daily login item comes from the displayed calendar (RepeatMode 1 wraps).</summary>
[Collection("StaticDB")]
public class DailyLoginCalendarTests
{
    private static uint Day(int y, int m, int d) => (uint)new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    [Fact]
    public void LootFor_WrapsIntoTheCalendar_AndReadsQuantityRows()
    {
        var cal = new Calendar { Id = DailyLoginCalendar.CalendarId, SecondsStart = Day(2015, 2, 1), SecondsEnd = Day(2015, 2, 11), RepeatMode = 1 };
        using var restore = DailyLoginCalendar.Override([cal],
        [
            new CalendarSchedule { CalendarId = cal.Id, Keyname = "daily_loot", Value = "98350", Amount = 1, SecondsStart = Day(2015, 2, 2), SecondsEnd = Day(2015, 2, 3) },
            new CalendarSchedule { CalendarId = cal.Id, Keyname = "daily_loot_quantity", Value = "3", Amount = 1, SecondsStart = Day(2015, 2, 2), SecondsEnd = Day(2015, 2, 3) },
            new CalendarSchedule { CalendarId = cal.Id, Keyname = "daily_loot", Value = "10", Amount = 125, SecondsStart = Day(2015, 2, 3), SecondsEnd = Day(2015, 2, 4) },
        ]);

        var direct = DailyLoginCalendar.LootFor(new DateTime(2015, 2, 2));
        Assert.Equal((98350u, 3), Assert.Single(direct));
        Assert.Equal((10u, 125), Assert.Single(DailyLoginCalendar.LootFor(new DateTime(2015, 2, 3))));
        // 10-day period: 2015-02-12 is the same calendar day as 2015-02-02
        Assert.Equal((98350u, 3), Assert.Single(DailyLoginCalendar.LootFor(new DateTime(2015, 2, 12))));
        Assert.Empty(DailyLoginCalendar.LootFor(new DateTime(2015, 2, 5)));
    }
}

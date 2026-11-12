#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB.Records.dbcharacter;

namespace GameServer.Systems.Economy;

/// <summary>
/// PIN (BUG-0155): the daily login calendar sent to the client and the item the server pays for today come from the
/// same SDB calendar. Calendar 10001 (Feb-May 2015) only had loot on a few days, so almost every day showed nothing
/// and offered no Claim, while the server paid a fixed 500 Crystite + item 93675. Calendar 10005 (02/02-31/03/2015,
/// RepeatMode 1) has one daily_loot per day; with RepeatMode 1 the client cycles it over the dates we send.
/// </summary>
public static class DailyLoginCalendar
{
    public const uint CalendarId = 10005;

    private static Calendar? _calendar;
    private static List<CalendarSchedule> _rows = [];

    public static void Load(IEnumerable<Calendar> calendars, IEnumerable<CalendarSchedule> schedules)
    {
        _calendar = calendars.FirstOrDefault(c => c.Id == CalendarId);
        _rows = schedules.Where(s => s.CalendarId == CalendarId).ToList();
    }

    /// <summary>Replaces the loaded calendar until the returned scope is disposed (tests share this static state).</summary>
    public static IDisposable Override(IEnumerable<Calendar> calendars, IEnumerable<CalendarSchedule> schedules)
    {
        var scope = new RestoreScope(_calendar, _rows);
        Load(calendars, schedules);
        return scope;
    }

    public static bool Loaded => _calendar != null && _rows.Count > 0;

    /// <summary>Calendar time for a real date: RepeatMode 1 wraps the date into the calendar window.</summary>
    public static uint MapToCalendar(DateTime utcDate)
    {
        var cal = _calendar ?? throw new InvalidOperationException("daily login calendar not loaded");
        long start = cal.SecondsStart, end = cal.SecondsEnd;
        long t = new DateTimeOffset(utcDate.Date, TimeSpan.Zero).ToUnixTimeSeconds();
        if (cal.RepeatMode == 1 && end > start)
        {
            long period = end - start;
            t = start + (((t - start) % period) + period) % period;
        }

        return (uint)t;
    }

    /// <summary>daily_loot of the calendar day that covers <paramref name="utcDate"/> (item, quantity).</summary>
    public static IReadOnlyList<(uint Item, int Quantity)> LootFor(DateTime utcDate)
    {
        if (!Loaded)
        {
            return [];
        }

        uint t = MapToCalendar(utcDate);
        var day = _rows.Where(r => r.SecondsStart <= t && t < (r.SecondsEnd > r.SecondsStart ? r.SecondsEnd : r.SecondsStart + 86400)).ToList();
        var quantity = day.FirstOrDefault(r => r.Keyname == "daily_loot_quantity");
        return day.Where(r => r.Keyname == "daily_loot" && uint.TryParse(r.Value, out _))
            .Select(r => (uint.Parse(r.Value), quantity != null && int.TryParse(quantity.Value, out var q) && q > 0 ? q : Math.Max(1, r.Amount)))
            .ToList();
    }

    private sealed class RestoreScope(Calendar? calendar, List<CalendarSchedule> rows) : IDisposable
    {
        public void Dispose()
        {
            _calendar = calendar;
            _rows = rows;
        }
    }
}

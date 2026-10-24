#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB;

namespace GameServer.Systems.Missions;

/// <summary>
/// Round 9 (2026-09-29): real bounties. Every prod-1962 bounty is a <c>clientmissions::Mission</c> of category 0
/// ("Shepherd", "Ronin", ... and their "[Rare]" twins). The client (Bounties.lua) shows 3 Quick, 5 Daily and 3 Weekly
/// cards; JSON keys come from FirefallClient.exe (bountyDefId, missionId, bountyType, bountyIsRare, ...).
/// Offers are deterministic per character and period (quick = hour, daily = UTC day, weekly = UTC week) so every
/// shard answers the same list. bountyDefId = mission id.
/// </summary>
public static class BountyBoard
{
    public static readonly (string Category, int Count)[] Categories = [("Quick", 3), ("Daily", 5), ("Weekly", 3), ("Group", 1)];

    /// <summary>Group bounties (Bounties.lua GROUP_BOUNTIES, 1 card): SDB "Group Bounty Hunter/Globetrotter", "Operation Buddy".</summary>
    public static readonly (uint Id, uint RareId)[] GroupPool = [(1028, 1029), (1026, 1027), (1020, 1021)];

    public static double RareChance { get; set; } = 0.10;

    public static bool IsBountyMission(uint missionId) => SDBInterface.GetMission(missionId) is { Category: 0, IsAchievement: 0 } m && m.Id >= 870;

    /// <summary>
    /// Solo bounty missions paired with their "[Rare]" twin (pairs built from the SDB localized names). Group bounties
    /// (1005/1020/1026/1028/1043), seasonal ones (Nian 1033-1036, Heart Candy 1037-1040), featured ARES-job bounties
    /// (1046-1051, need the job board) and the duplicate 941 are left out.
    /// </summary>
    /// Round 26: 881/950 Prospector and 900/969 Plutocrat (convert crystite to credits: no conversion exists in this
    /// build) and 938/995 Skyrocket (the Skydock encounter does not exist) are not offered: they could never complete.
    public static readonly (uint Id, uint RareId)[] SoloPool =
    [
        (870, 940), (871, 942), (872, 943), (873, 944), (874, 945), (875, 946), (877, 947), (878, 948), (880, 949),
        (882, 951), (883, 952), (884, 953), (885, 954), (886, 955), (887, 956), (888, 957), (889, 958), (890, 959), (891, 960),
        (892, 961), (893, 962), (894, 963), (895, 964), (896, 965), (897, 966), (898, 967), (899, 968), (901, 970),
        (902, 971), (903, 972), (904, 973), (905, 974), (918, 975), (919, 976), (920, 977), (921, 978), (922, 979), (923, 980),
        (924, 981), (925, 982), (926, 983), (927, 984), (928, 985), (929, 986), (930, 987), (931, 988), (932, 989), (933, 990),
        (934, 991), (935, 992), (936, 993), (937, 994), (939, 996), (997, 998), (1007, 1008), (1030, 1031), (1041, 1042),
    ];

    /// <summary>Featured ARES-job bounties (need the job board, ArcJobService).</summary>
    public static readonly (uint Id, uint RareId)[] FeaturedJobPool = [(1046, 0), (1047, 0), (1048, 0), (1049, 0), (1050, 0), (1051, 0)];

    /// <summary>Lunar New Year (Nian Beast, 1033-1036) and Valentine's (Heart Candy, 1037-1040) bounties.</summary>
    public static readonly (uint Id, uint RareId)[] NianPool = [(1033, 1034), (1035, 1036)];

    public static readonly (uint Id, uint RareId)[] HeartCandyPool = [(1037, 1038), (1040, 1039)];

    /// <summary>Lunar New Year window (20 Jan - 28 Feb UTC, when the retail Nian event ran).</summary>
    public static bool IsLunarNewYear(DateTime utcNow) => (utcNow.Month == 1 && utcNow.Day >= 20) || utcNow.Month == 2;

    /// <summary>Valentine's window (1-21 Feb UTC).</summary>
    public static bool IsValentines(DateTime utcNow) => utcNow.Month == 2 && utcNow.Day <= 21;

    public static List<(uint Id, uint RareId)> Pool() => Pool(DateTime.UtcNow);

    public static List<(uint Id, uint RareId)> Pool(DateTime utcNow)
    {
        IEnumerable<(uint Id, uint RareId)> pool = SoloPool.Concat(FeaturedJobPool);
        if (IsLunarNewYear(utcNow))
        {
            pool = pool.Concat(NianPool);
        }

        if (IsValentines(utcNow))
        {
            pool = pool.Concat(HeartCandyPool);
        }

        return pool.Where(p => SDBInterface.GetMission(p.Id) != null).ToList();
    }

    public static long PeriodStart(string category, DateTime utcNow)
    {
        var start = category switch
        {
            "Quick" => new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, 0, 0, DateTimeKind.Utc),
            "Weekly" => utcNow.Date.AddDays(-(((int)utcNow.DayOfWeek + 5) % 7)), // Tuesday reset
            _ => utcNow.Date,
        };
        return new DateTimeOffset(DateTime.SpecifyKind(start, DateTimeKind.Utc)).ToUnixTimeSeconds();
    }

    /// <summary>The offers of one category for a character and period.</summary>
    public static List<(uint MissionId, bool Rare)> Offers(ulong characterId, string category, DateTime utcNow)
    {
        var pool = category == "Group" ? GroupPool.Where(p => SDBInterface.GetMission(p.Id) != null).ToList() : Pool(utcNow);
        int count = Categories.First(c => c.Category == category).Count;
        if (pool.Count == 0)
        {
            return [];
        }

        long period = PeriodStart(category, utcNow);
        var rng = new Random(unchecked((int)((characterId & 0xffffffffffffff00ul) ^ (ulong)period ^ (ulong)category.GetHashCode(StringComparison.Ordinal))));
        return pool.OrderBy(_ => rng.Next()).Take(count)
            .Select(p => p.RareId != 0 && rng.NextDouble() < RareChance ? (p.RareId, true) : (p.Id, false)).ToList();
    }

    public static object ToJson(uint missionId, string category, bool rare, string status)
    {
        var m = SDBInterface.GetMission(missionId);
        return new
        {
            localizedName = string.Empty, // the client resolves localizedNameId
            bountyLevelBandId = 1,
            missionStatus = status,
            localizedNameId = m?.LocalizedNameId ?? 0,
            bountyIsRare = rare,
            bountyRareChance = RareChance,
            bountyLevelBandMinLevel = 1,
            bountyLevelBandMaxLevel = 45,
            bountyEvent = "None",
            bountyType = category,
            bountyDefId = missionId,
            missionId,
        };
    }

    public static string CategoryJson(string category, DateTime utcNow, IEnumerable<object> bounties)
        => System.Text.Json.JsonSerializer.Serialize(new { category, activationtime = PeriodStart(category, utcNow), lastresettime = PeriodStart(category, utcNow), bounties = bounties.ToArray() });

}

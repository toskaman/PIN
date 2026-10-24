#nullable enable
using System;
using System.Linq;

namespace GameServer.Systems.Missions;

/// <summary>
/// Round 9 (2026-09-29): story NPCs of the "Meet / Speak / Report to X" objectives. Monster ids are the SDB
/// characters of the same name; the place is the outpost the objective or mission text names ("Meet Lt. Draper at
/// Accord HQ in Copa", "Meet with LeRoy in Shanty Town", "Meet Commander Finch in Stonewall", "Meet Oilspill at
/// Andreev Station", "Meet Captain Dunai at Tecumseh Air Base"...). Outpost ids/positions: CustomData/outpost.json.
/// Where the text names no place, the NPC stands at the hub of the zone the mission is set in.
/// </summary>
public static class MissionNpcs
{
    public sealed record Npc(string Token, uint MonsterId, uint ZoneId, uint OutpostId, string Place, System.Numerics.Vector3? RetailPosition = null);

    // Round 24: positions the retail server streamed for these characters (2016-11-15 capture,
    // research/captures/2016-11-15/NPC_SPAWNS.csv). The others are still placed at their outpost.
    private static System.Numerics.Vector3 R(float x, float y, float z) => new(x, y, z);

    public static readonly Npc[] All =
    [
        new("draper", 2478, 448, 23, "Copacabana", R(-617.7f, -349.8f, 454.7f)),
        new("harrelson", 2480, 448, 39, "Cerrado Plains"),
        new("cato", 2471, 448, 35, "Northern Shores", R(-337.1f, 744.2f, 429.2f)),
        new("prince", 2787, 448, 27, "Broken Shores"),
        new("finch", 2794, 448, 21, "Stonewall"),
        new("leroy", 2796, 448, 22, "Shanty Town"),
        new("song", 2851, 448, 23, "Copacabana"),
        new("hammer", 787, 448, 30, "Thump Dump"),
        new("platt", 2585, 448, 23, "Copacabana"),
        new("fuller", 1062, 448, 23, "Copacabana"),
        new("ratchet", 502, 448, 23, "Copacabana", R(-547.0f, -427.6f, 455.4f)),
        new("crank", 1429, 448, 23, "Copacabana", R(-544.5f, -423.7f, 455.3f)),
        new("cortese", 2793, 448, 18, "Trans Hub Command"),
        new("oilspill", 358, 1030, 56, "Andreev Station"),
        new("bruce", 3112, 1030, 55, "Forward Operating Base Sagan"),
        new("dunai", 3006, 1030, 66, "Tecumseh Airbase"),
        new("rasheed", 3086, 162, 72, "Forward Operating Base: Harpoon"),
        new("levv?y", 2578, 448, 36, "Nutretic Processing"), // SDB 2578 "Sergeant Levy" (mission 838 text: "Sgt. LeVvy")
    ];

    public static bool IsTalkObjective(string title) =>
        System.Text.RegularExpressions.Regex.IsMatch((title ?? string.Empty).ToLowerInvariant(), @"^(meet|speak|talk|report|check in|rendezvous)\b");

    /// <summary>The NPC an un-waypointed talk objective asks for, or null.</summary>
    public static Npc? Resolve(ObjectiveProgress obj)
    {
        if (obj == null || obj.WaypointId != 0 || !IsTalkObjective(obj.Title))
        {
            return null;
        }

        var text = (obj.Title + " " + obj.Description).ToLowerInvariant();
        return All.FirstOrDefault(n => System.Text.RegularExpressions.Regex.IsMatch(text, @"\b" + n.Token + @"\b"));
    }

    /// <summary>Distance (m) at which walking up to the NPC counts as meeting them.</summary>
    public const float MeetRadius = 8f;
}

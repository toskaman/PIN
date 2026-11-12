using System;
using System.Collections.Generic;

namespace WebHost.ClientApi.Characters.Models;

public class Character
{
    public ulong CharacterGuid { get; set; }
    public string Name { get; set; }
    public string UniqueName { get; set; }
    public bool IsDev { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public int TitleId { get; set; }
    public int TimePlayedSecs { get; set; }
    public bool NeedsNameChange { get; set; }
    public int MaxFrameLevel { get; set; }
    public int FrameSdbId { get; set; }
    public int CurrentLevel { get; set; }
    public int Gender { get; set; }
    public string CurrentGender { get; set; }
    public int EliteRank { get; set; }
    public DateTime LastSeenAt { get; set; }
    public Visuals Visuals { get; set; }
    public IEnumerable<Gear> Gear { get; set; }
    public int ExpiresIn { get; set; }
    public string Race { get; set; }
    public IEnumerable<int> Migrations { get; set; }
    public List<Items> BagItems { get; set; } = [];
    public List<Resources> Resources { get; set; } = [];
    /// <summary>Zero preserves legacy migration; new player inventories are authoritative from creation.</summary>
    public int InventorySchema { get; set; }
    public uint Crystite { get; set; } = 10000;
    public uint RedBeans { get; set; } = 100;
    public float LastPosX { get; set; }
    public float LastPosY { get; set; }
    public float LastPosZ { get; set; }
    public uint LastZoneId { get; set; }
    public uint CurrentHealth { get; set; }
    public uint Experience { get; set; }
    public Dictionary<string, List<uint>> FramePerks { get; set; } = new();
    public uint ActiveMissionId { get; set; } = 0;
    public List<uint> CompletedMissions { get; set; } = [];
    public bool TutorialCompleted { get; set; } = false;
    public ulong ZoneUnlocks { get; set; } = 0;
    public ulong RegionUnlocks { get; set; } = 0;
    public string LastLoginDate { get; set; }
    public int ConsecutiveDays { get; set; } = 1;
    public int ClaimedStreakDay { get; set; } = 0;
    public bool DailyItemClaimed { get; set; } = false;

    /// <summary>Round 7: owning account (Services.AccountStore uid); empty for characters created before accounts.</summary>
    public string AccountUid { get; set; }

    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement> ExtensionData { get; set; }
}

public class CharacterData
{
    public string Key { get; set; }
    public string Namespace { get; set; }
    public string Value { get; set; }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using Serilog;

namespace GameServer.Systems.Encounters.Encounters;

public enum DynamicAmbushType
{
    ChosenDropPod,
    BanditAmbush
}

public class DynamicAmbushConfig
{
    public DynamicAmbushType Type { get; init; } = DynamicAmbushType.ChosenDropPod;
    public string Name { get; init; } = "Chosen Drop Pod Incursion";
    public uint[] MonsterTypeIds { get; init; } = [1196, 1196, 543, 484]; // 2 Chosen Grunts, 1 Sniper, 1 Officer
    public uint RewardXp { get; init; } = 2000;
    public uint RewardCrystite { get; init; } = 750;
    public uint LifetimeSeconds { get; init; } = 300; // 5 min timeout
    public float SpawnRadius { get; init; } = 12.0f;

    /// <summary>Round 9: text the bounty/mission objectives use for this encounter ("Complete the Campfire encounter").</summary>
    public string Keyword { get; init; } = "drop pod";

    /// <summary>Round 9: friendly NPC to keep alive (rescue encounters); its death fails the encounter.</summary>
    public uint ProtectMonsterId { get; init; }

    /// <summary>Round 9: ARES job (dbencounterdata::Arcs id) this encounter runs for, 0 for a world encounter.</summary>
    public uint ArcId { get; init; }

    /// <summary>Round 9: only spawned during its season (Nian: Lunar New Year window).</summary>
    public bool Seasonal { get; init; }
}

/// <summary>
/// Round 9 (2026-09-29): the open-world encounters prod-1962 bounties ask for (SDB mission texts 918-939:
/// "Complete the Super Bugs / Wounded Tanken / Campfire / Aranha Infestation / Crossfire / Firefight / Bandit Cache /
/// Brontodon Carcass / Bird Ambush / Loot Pinata / Ambush / Captive Civilian Rescue / Brontodon King encounter").
/// The retail server scripts are lost; each is rebuilt as a fight against the SDB creatures its name describes.
/// </summary>
public static class AmbientEncounterCatalog
{
    public static readonly DynamicAmbushConfig[] All =
    [
        new() { Type = DynamicAmbushType.ChosenDropPod, Name = "Chosen Drop Pod Incursion", Keyword = "drop pod", MonsterTypeIds = [1196, 1196, 543, 484] },
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Bandit Ambush Patrol", Keyword = "ambush", MonsterTypeIds = [1304, 1304, 2407, 2407], RewardXp = 1500, RewardCrystite = 500 },
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Super Bugs", Keyword = "super bugs", MonsterTypeIds = [2346, 2342, 2342], RewardXp = 1800, RewardCrystite = 600 }, // SDB 824704 "Super Bugs - Giant Aranha", monster 2346
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Wounded Tanken", Keyword = "wounded tanken", MonsterTypeIds = [2342, 2342, 2343], ProtectMonsterId = 1180, RewardXp = 1500, RewardCrystite = 500 }, // SDB 858xxx "come to the aid of a wounded bandit" (Wounded Bandit 1180 must survive)
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Bandit Campfire", Keyword = "campfire", MonsterTypeIds = [1304, 1304, 1304, 894], RewardXp = 1500, RewardCrystite = 500 }, // SDB: campfires "belong to the local Black Hills Gang bandits" (1304)
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Aranha Infestation", Keyword = "aranha infestation", MonsterTypeIds = [2342, 2342, 2343, 1198], RewardXp = 1800, RewardCrystite = 600 },
        new() { Type = DynamicAmbushType.ChosenDropPod, Name = "Crossfire", Keyword = "crossfire", MonsterTypeIds = [1196, 543, 512, 514], RewardXp = 2000, RewardCrystite = 750 },
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Firefight", Keyword = "firefight", MonsterTypeIds = [514, 529, 512, 513], RewardXp = 1800, RewardCrystite = 600 },
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Bandit Cache", Keyword = "bandit cache", MonsterTypeIds = [512, 529, 894], RewardXp = 1500, RewardCrystite = 750 },
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Brontodon Carcass", Keyword = "brontodon carcass", MonsterTypeIds = [506, 347, 506], RewardXp = 1500, RewardCrystite = 500 },
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Bird Ambush", Keyword = "bird ambush", MonsterTypeIds = [2412, 2412, 1442], RewardXp = 1500, RewardCrystite = 500 },
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Loot Pinata", Keyword = "loot pinata", MonsterTypeIds = [1009, 1009, 1009, 1009], RewardXp = 1500, RewardCrystite = 1000 }, // SDB 858240 "Kleptomaniac L-Series drones" (closest SDB drone: 1009)
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Captive Civilian Rescue", Keyword = "captive civilian", MonsterTypeIds = [512, 513, 514, 894], ProtectMonsterId = 2075, RewardXp = 1800, RewardCrystite = 600 }, // SDB 858256 "Assault these bandits and rescue the Captive Civilians" (Civilian Hostage 2075)
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Nian Beast", Keyword = "nian beast", MonsterTypeIds = [3106, 3170, 3171, 3172], RewardXp = 3000, RewardCrystite = 1500, Seasonal = true }, // SDB 3106 "Nian" + Nian Worshippers (Lunar New Year)
        new() { Type = DynamicAmbushType.BanditAmbush, Name = "Brontodon King", Keyword = "brontodon king", MonsterTypeIds = [2077, 634, 634], RewardXp = 3000, RewardCrystite = 1500 }, // SDB monster 2077 "Brontodon King" + herd
    ];
}

public class DynamicAmbushEncounter : BaseEncounter, ICanTimeout
{
    private static readonly ILogger Logger = Log.ForContext<DynamicAmbushEncounter>();

    public DynamicAmbushConfig Config { get; }
    public Vector3 SpawnCenter { get; }
    public List<ulong> SpawnedMobIds { get; } = [];
    public bool IsCompleted { get; private set; }
    private int _totalMobsSpawned;

    public DynamicAmbushEncounter(
        IShard shard,
        ulong entityId,
        HashSet<INetworkPlayer>? participants,
        Vector3 spawnCenter,
        DynamicAmbushConfig? config = null)
        : base(shard, entityId, participants ?? [])
    {
        SpawnCenter = spawnCenter;
        Config = config ?? new DynamicAmbushConfig();

        SpawnMobs();
        Shard.EncounterMan?.SetRemainingLifetime(this, Config.LifetimeSeconds * 1000);
        Shard.EncounterMan?.StartUpdatingEncounter(this);
    }

    private ulong _protectedId;

    private void SpawnMobs()
    {
        if (Shard.EntityMan == null)
        {
            return;
        }

        if (Config.ProtectMonsterId != 0)
        {
            var protectedNpc = Shard.EntityMan.SpawnCharacter(Config.ProtectMonsterId, SpawnCenter);
            _protectedId = protectedNpc?.EntityId ?? 0;
        }

        // Round 10: patch 1.6.1942 (11 Feb 2016): "Nian should now properly scale in difficulty depending on the amount
        // of players participating" - seasonal encounters add one wave of their roster per extra nearby player.
        var roster = Config.MonsterTypeIds;
        if (Config.Seasonal && Shard.Clients != null)
        {
            int nearby = Shard.Clients.Values.Count(c => c?.CharacterEntity != null && System.Numerics.Vector3.Distance(c.CharacterEntity.Position, SpawnCenter) <= 80f);
            roster = Enumerable.Repeat(Config.MonsterTypeIds, Math.Clamp(nearby, 1, 5)).SelectMany(x => x).ToArray();
        }

        var count = roster.Length;
        var angleStep = count > 0 ? (Math.PI * 2.0) / count : 0;
        for (int i = 0; i < count; i++)
        {
            var typeId = roster[i];
            var angle = i * angleStep;
            var offset = new Vector3(
                (float)Math.Cos(angle) * Config.SpawnRadius,
                (float)Math.Sin(angle) * Config.SpawnRadius,
                0f);

            var spawnPos = SpawnCenter + offset;
            var ground = Shard.Physics?.GetGroundHeight(spawnPos);
            if (ground.HasValue)
            {
                spawnPos.Z = ground.Value + 0.5f;
            }

            try
            {
                var mob = Shard.EntityMan.SpawnCharacter(typeId, spawnPos);
                if (mob != null)
                {
                    SpawnedMobIds.Add(mob.EntityId);
                    _totalMobsSpawned++;
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to spawn mob {TypeId} for encounter {EncounterId}", typeId, EntityId);
            }
        }
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (IsCompleted)
        {
            return;
        }

        if (_protectedId != 0 && (!Shard.Entities.TryGetValue(_protectedId, out var protectedEntity) || (protectedEntity is Entities.Character.CharacterEntity pc && pc.CurrentHealth <= 0)))
        {
            Logger.Information("Dynamic encounter {EncounterId} ({Name}) failed: the protected NPC died", EntityId, Config.Name);
            OnFailure();
            return;
        }

        if (_totalMobsSpawned == 0)
        {
            Logger.Warning("Dynamic encounter {EncounterId} ({Name}) spawned 0 mobs, terminating as failed", EntityId, Config.Name);
            OnFailure();
            return;
        }

        // Auto-enroll nearby players if not already enrolled, and prune disconnected players
        if (Shard.Clients != null)
        {
            foreach (var client in Shard.Clients.Values)
            {
                if (client?.CharacterEntity != null && !Participants.Contains(client))
                {
                    if (Vector3.Distance(client.CharacterEntity.Position, SpawnCenter) <= 60.0f)
                    {
                        Participants.Add(client);
                    }
                }
            }
        }

        Participants.RemoveWhere(p => p == null || p.CharacterEntity == null);

        if (Shard.Entities == null)
        {
            return;
        }

        // Check if all spawned mobs are dead or removed
        SpawnedMobIds.RemoveAll(id =>
            !Shard.Entities.ContainsKey(id) ||
            (Shard.Entities[id] is CharacterEntity c && (c.CurrentHealth <= 0 || !c.Alive)));

        if (SpawnedMobIds.Count == 0)
        {
            OnSuccess();
        }
    }

    public void OnTimeOut()
    {
        if (IsCompleted)
        {
            return;
        }

        Logger.Information("Dynamic encounter {EncounterId} ({Name}) timed out", EntityId, Config.Name);
        OnFailure();
    }

    public override void OnSuccess()
    {
        if (IsCompleted)
        {
            return;
        }

        if (Config.ArcId != 0 && Participants.Any(p => p == null
            || !Systems.Missions.ArcJobService.IsActiveEncounter(p.CharacterId, Config.ArcId, EntityId)))
        {
            OnFailure();
            return;
        }

        IsCompleted = true;
        Logger.Information("Dynamic encounter {EncounterId} ({Name}) successfully completed", EntityId, Config.Name);

        // Distribute rewards
        const uint crystiteResourceId = 10;
        foreach (var p in Participants)
        {
            if (p?.CharacterEntity != null)
            {
                p.CharacterEntity.AddExperience(Config.RewardXp, rewardType: (byte)XpRewardType.FromEncounter);
                if (Config.RewardCrystite > 0)
                {
                    p.Inventory?.AddItemOrResource(crystiteResourceId, Config.RewardCrystite);
                }

                if (p.NetChannels != null && p.NetChannels.TryGetValue(ChannelType.ReliableGss, out var reliableChannel))
                {
                    var displayRewards = new DisplayRewards
                    {
                        ResourceTargetId = new EntityId { Backing = 0 },
                        Experience = Config.RewardXp,
                        Reputations = [],
                        Rewards1 = Config.RewardCrystite > 0
                            ? [new RewardInfoData { SdbId = crystiteResourceId, Quantity = (ushort)Config.RewardCrystite, Quality = 0 }]
                            : [],
                        Rewards2 = [],
                        Stats = [new StatInfo { NameId = 1001, Type = StatInfo.StatType.Amount, Value = 1.0f, Unk3 = string.Empty }],
                        Unk1 = 0,
                        IndexId = 1,
                        DisplayQuality = 2,
                        ScreenType = 0,
                        ResourceTargetType = 0,
                        TitleTextId = 11861,
                    };
                    reliableChannel.SendMessage(displayRewards, p.CharacterEntity.EntityId);
                }
            }
        }

        // Round 9: feeds bounty/mission objectives naming this encounter.
        foreach (var p in Participants)
        {
            Shard.Missions?.OnEncounterCompleted(p, Config.Keyword, Config.Name.ToLowerInvariant(), "wandering encounter");
            if (Config.ArcId != 0)
            {
                Systems.Missions.ArcJobService.OnJobCompleted(p, Shard, Config.ArcId, EntityId);
            }
        }

        CleanupEntities();
        base.OnSuccess();
    }

    public override void OnFailure()
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        if (Config.ArcId != 0)
        {
            foreach (var p in Participants)
            {
                if (p != null)
                {
                    Systems.Missions.ArcJobService.OnJobFailed(p.CharacterId, Config.ArcId, EntityId);
                }
            }
        }

        CleanupEntities();
        base.OnFailure();
    }

    private void CleanupEntities()
    {
        // Summoned adds (e.g. drop pod elites calling minions) are owned by our mobs but not in SpawnedMobIds.
        if (Shard.Entities != null && SpawnedMobIds.Count > 0)
        {
            var owners = new HashSet<ulong>(SpawnedMobIds);
            var summons = Shard.Entities.Values
                .OfType<global::GameServer.Entities.BaseAptitudeEntity>()
                .Where(e => e.Owner != null && owners.Contains(e.Owner.EntityId))
                .Select(e => e.EntityId)
                .ToList();
            foreach (var id in summons)
            {
                Shard.EntityMan?.Remove(id);
            }
        }

        foreach (var id in SpawnedMobIds)
        {
            if (Shard.Entities != null && Shard.Entities.ContainsKey(id))
            {
                Shard.EntityMan?.Remove(id);
            }
        }
        SpawnedMobIds.Clear();
        if (_protectedId != 0 && Shard.Entities != null && Shard.Entities.ContainsKey(_protectedId))
        {
            Shard.EntityMan?.Remove(_protectedId); // rescued / gone
        }
    }
}

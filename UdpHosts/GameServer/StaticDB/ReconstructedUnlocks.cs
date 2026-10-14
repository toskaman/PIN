#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Serilog;

namespace GameServer.StaticDB;

/// <summary>
/// AUDIT: parameters of the server-only unlock commands (UnlockCerts, UnlockWarpaints, UnlockOrnaments, UnlockDecals,
/// UnlockPatterns, UnlockHeadAccessories, UnlockContent, UnlockVisualOverrides, GrantOwnerItem) reconstructed from the
/// retail client SDB by PIN.Tests.Audit.UnlockReconstructionTests (rules: guard / recipe / name; see
/// research/audit/UNLOCK_RECONSTRUCTION.md). Commands without evidence are absent.
/// </summary>
public static class ReconstructedUnlocks
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/unlock_params.json";

    private static readonly object Gate = new();
    private static Dictionary<uint, Entry>? _entries;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public string Group { get; set; } = string.Empty;
        public List<uint> Ids { get; set; } = [];
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;

        /// <summary>Items only: quantity granted; negative = taken from the owner (combine ingredients).</summary>
        public int Quantity { get; set; } = 1;

        /// <summary>Rentals: unlock lifetime in seconds, 0 = permanent.</summary>
        public int DurationSeconds { get; set; }
    }

    public static Entry? Get(uint commandId)
    {
        EnsureLoaded();
        return _entries!.GetValueOrDefault(commandId);
    }

    /// <summary>Test hook: adds or replaces entries (the loaded table is kept).</summary>
    public static void Set(IEnumerable<Entry> entries)
    {
        EnsureLoaded();
        lock (Gate)
        {
            var copy = new Dictionary<uint, Entry>(_entries!);
            foreach (var e in entries)
            {
                copy[e.Id] = e;
            }

            _entries = copy;
        }
    }

    private static void EnsureLoaded()
    {
        if (_entries != null)
        {
            return;
        }

        lock (Gate)
        {
            if (_entries != null)
            {
                return;
            }

            var list = ReconstructedJson.Load<Entry>(RelativePath);
            _entries = list.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        }
    }
}

/// <summary>AUDIT: loader for the evidence-based reconstruction tables in StaticDB/CustomData/Reconstructed.</summary>
public static class ReconstructedJson
{
    public static List<T> Load<T>(string relativePath)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, relativePath),
            Path.Combine(Directory.GetCurrentDirectory(), relativePath),
            Path.Combine(Directory.GetCurrentDirectory(), "UdpHosts", "GameServer", relativePath),
        };

        var path = candidates.FirstOrDefault(File.Exists);
        if (path == null)
        {
            Log.Warning("Reconstructed data {Path} not found", relativePath);
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
                PropertyNameCaseInsensitive = true,
            }) ?? [];
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to read reconstructed data {Path}", path);
            return [];
        }
    }
}

/// <summary>
/// AUDIT: tags removed by each RemoveEffectByTag command, reconstructed by PIN.Tests.Audit.EffectTagEvidenceTests
/// (rules: checked / exclusive / own; see research/audit/REMOVE_EFFECT_BY_TAG_EVIDENCE.md).
/// </summary>
public static class ReconstructedEffectTags
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/remove_effect_by_tag.json";
    private static Dictionary<uint, Entry>? _entries;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public List<uint> Tags { get; set; } = [];
        public string Rule { get; set; } = string.Empty;
    }

    public static Entry? Get(uint commandId)
    {
        _entries ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _entries.GetValueOrDefault(commandId);
    }

    public static void Set(IEnumerable<Entry> entries)
    {
        Get(0);
        var copy = new Dictionary<uint, Entry>(_entries!);
        foreach (var e in entries)
        {
            copy[e.Id] = e;
        }

        _entries = copy;
    }
}

/// <summary>
/// AUDIT: class certificates of each chassis ("Assault Type" + "Firecat - Assault Type", ...), rebuilt from the
/// certificate names and checked against the retail login UnlocksUpdate (research/audit/FRAME_CERTIFICATES.md).
/// The retail server sends them per frame (UnlockGroupEntry.Unk1 = chassis) and the client needs them to equip the
/// frame's class items (lib_Items.HasRequiredItemCerts / dbitems::ItemCertificateRequirements).
/// </summary>
public static class FrameCertificates
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/frame_certificates.json";
    private static Dictionary<uint, List<uint>>? _map;

    public sealed class Entry
    {
        public uint Chassis { get; set; }
        public string Name { get; set; } = string.Empty;
        public List<uint> Certificates { get; set; } = [];
    }

    public static IReadOnlyList<uint> For(uint chassisId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Chassis).ToDictionary(g => g.Key, g => g.First().Certificates);
        return _map.TryGetValue(chassisId, out var list) ? list : [];
    }
}

/// <summary>
/// AUDIT: rental activation items whose ability is missing from the retail client SDB (e.g. 142257 "Activate Reusable
/// Jump Pad 7 Day" → ability 41663). Their siblings run AddAccountGroup, which grants a time-limited
/// cache_item_unlocks entry for the reusable item; the item name gives both (research/audit/UNLOCK_RECONSTRUCTION.md).
/// </summary>
public static class RentalItems
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/rental_items.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Item { get; set; }
        public uint MissingAbility { get; set; }
        public uint Unlock { get; set; }
        public int DurationSeconds { get; set; }
        public string Evidence { get; set; } = string.Empty;
    }

    public static Entry? Get(uint itemSdbId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Item).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(itemSdbId);
    }
}

/// <summary>
/// AUDIT: NPCEquipMonster parameters reconstructed by NpcEquipMonsterReconstructionTests (polymorph consumables: the
/// monster named like the ability/item; the REMOVE chain of the polymorph effect turns the entity back).
/// </summary>
public static class NpcEquipMonsterParams
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/npc_equip_monster.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint MonsterId { get; set; }
        public bool Revert { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public static Entry? Get(uint commandId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(commandId);
    }
}

/// <summary>
/// AUDIT: EquipLoadout parameters reconstructed by NpcEquipMonsterReconstructionTests: the polymorph consumables
/// equip the "Polymorph: X Battleframe" chassis item for the duration of their status effect.
/// </summary>
public static class EquipLoadoutParams
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/equip_loadout.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint ChassisId { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public static Entry? Get(uint commandId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(commandId);
    }
}

/// <summary>
/// AUDIT: TinyObjectCreate.Type reconstructed by TinyObjectReconstructionTests (research/audit/TINY_OBJECTS.md): the
/// creator's ability graph and the tiny object's spawn/hit effect graph reference the same effects, abilities or item
/// stats; ties between equally supported types are broken by command-id proximity.
/// </summary>
public static class TinyObjectCreateParams
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/tiny_object_create.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint Type { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public static uint TypeFor(uint commandId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(commandId)?.Type ?? 0;
    }
}

/// <summary>
/// AUDIT: TemporaryEquipment weapons reconstructed by TemporaryEquipmentReconstructionTests from the item-stat names the
/// owning effect reads ("Accord Chemical Sprayer Duration" → weapon "Accord Chemical Sprayer I").
/// </summary>
public static class TemporaryEquipmentParams
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/temporary_equipment.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint ItemId { get; set; }
        public string Slot { get; set; } = "Primary";
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public static Entry? Get(uint commandId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(commandId);
    }
}

/// <summary>
/// AUDIT: DeployableSpawn deployable types reconstructed by DeployableSpawnReconstructionTests (ability/item named like the
/// deployable, or shared effect/ability/item-stat evidence; 19/19 agreement with the community-filled ids).
/// </summary>
public static class DeployableSpawnParams
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/deployable_spawn.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint DeployableTypeId { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public static uint TypeFor(uint commandId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(commandId)?.DeployableTypeId ?? 0;
    }
}

/// <summary>
/// Server-only NPCSpawn.MonsterId reconstructed from the client SDB (see research/audit/NPC_SPAWN.md): the creator
/// (ability, item or deployable) is named like the monster or its weapon, pets prefer the "Pet X" monster and the pet
/// faction, and a chain applying the same rare follow-up effect as a resolved spawn spawns the same monster.
/// </summary>
public static class NpcSpawnParams
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/npc_spawn.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint MonsterId { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public static uint MonsterFor(uint commandId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(commandId)?.MonsterId ?? 0;
    }
}

/// <summary>
/// Server-only ApplyPermanentEffect statusfx reconstructed for boost consumables (research/audit/BOOSTS.md): the item
/// name gives gain, percentage and duration, the retail capture gives the stat of each gain slot.
/// </summary>
public static class BoostParams
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/boost_params.json";
    private static Dictionary<uint, Entry>? _map;

    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint EffectId { get; set; }
        public uint DurationSeconds { get; set; }
        public bool Permanent { get; set; }

        /// <summary>The effect carries its own duration (candies, Friendship Boost): applied as a status effect.</summary>
        public bool ApplyEffect { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public static Entry? Get(uint commandId)
    {
        _map ??= ReconstructedJson.Load<Entry>(RelativePath).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        return _map.GetValueOrDefault(commandId);
    }
}

/// <summary>
/// Items the timed daily reward rolls (research/audit/BOOSTS.md): the retail 2016 capture rolled 124612 "+10% CY for
/// the next 15 minutes" then 96769 "+10% XP, CY, and Reputation for the next 60 minutes"; the pool is every reward item
/// whose ability only grants zone-factor boosts. AUDIT pass 7: the roll follows the stage (capture stage 0 → 124612,
/// stage 1 → 96769; a 2016 forum post describes the same first and second "playtime rewards"); later stages are not
/// documented and roll uniformly from the pool.
/// </summary>
public static class DailyRewardPool
{
    public const string RelativePath = "StaticDB/CustomData/Reconstructed/daily_reward_pool.json";
    private static List<Entry>? _pool;

    public sealed class Entry
    {
        public uint ItemId { get; set; }
        public uint AbilityId { get; set; }
        public string Name { get; set; } = string.Empty;

        /// <summary>Stage whose retail roll was this item (-1: none observed).</summary>
        public int RetailStage { get; set; } = -1;
    }

    public static IReadOnlyList<Entry> Items => _pool ??= ReconstructedJson.Load<Entry>(RelativePath).ToList();

    /// <summary>The item the timed daily reward rolls at this stage: the retail one when known, else a uniform pick.</summary>
    public static Entry? ForStage(int stage, Random? random = null)
    {
        var pool = Items;
        if (pool.Count == 0)
        {
            return null;
        }

        return pool.FirstOrDefault(e => e.RetailStage == stage) ?? pool[(random ?? Random.Shared).Next(pool.Count)];
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GameServer.Data;
using Serilog;

namespace GameServer.Systems.Persistence;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): writes each connected character's inventory snapshot to the local store when it
/// changed (checked every <see cref="IntervalMs"/>) and synchronously on disconnect. The snapshot is taken on the
/// shard thread; the file write runs in the background. Version tracking is process-wide so a zone transfer
/// between shards neither loses nor duplicates a save.
/// </summary>
public static class InventoryAutosave
{
    public const ulong IntervalMs = 30_000;

    private static readonly ConcurrentDictionary<ulong, int> _savedVersion = new();
    private static readonly ConcurrentDictionary<ulong, uint> _savedBeans = new();
    private static readonly ILogger Logger = Log.ForContext(typeof(InventoryAutosave));

    /// <summary>Replaceable writer (tests).</summary>
    public static Func<ulong, InventorySnapshot, bool> Writer { get; set; } = LocalCharacterPersistence.SaveInventorySnapshot;

    private static readonly ConcurrentDictionary<ulong, InventorySnapshot> _baseline = new();

    /// <summary>Replaceable reader of the saved characters (tests).</summary>
    public static Func<Dictionary<ulong, CharacterFileRecord>> Reader { get; set; } = LocalCharacterPersistence.LoadAllCharacters;

    /// <summary>
    /// Snapshots every dirty character; returns the number of saves queued.
    /// Web services (mail claims, market, store, salvage) still write Crystite/resources/bag items straight into the
    /// save file. Before overwriting it, the difference between the file and what this server last wrote (or first
    /// saw) is applied to the live inventory, so those grants and debits are merged instead of lost.
    /// </summary>
    public static int SaveDirty(IEnumerable<INetworkPlayer> players, bool background = true)
    {
        int queued = 0;
        Dictionary<ulong, CharacterFileRecord> files = null;
        foreach (var player in players)
        {
            if (player?.Inventory != null && player.CharacterId != 0 && player.Status == IPlayer.PlayerStatus.Playing)
            {
                files ??= Reader() ?? new();
                if (files.TryGetValue(player.CharacterId & 0xffffffffffffff00ul, out var record))
                {
                    MergeExternalChanges(player, record);
                }
            }

            if (TrySnapshot(player, out var characterId, out var version, out var snapshot))
            {
                queued++;
                if (background)
                {
                    Task.Run(() => Write(characterId, version, snapshot));
                }
                else
                {
                    Write(characterId, version, snapshot);
                }
            }
        }

        return queued;
    }

    /// <summary>Synchronous save used when a player leaves the server.</summary>
    public static bool SaveNow(INetworkPlayer player)
        => TrySnapshot(player, out var characterId, out var version, out var snapshot) && Write(characterId, version, snapshot);

    public static void Forget(ulong characterId)
    {
        _savedVersion.TryRemove(characterId, out _);
        _savedBeans.TryRemove(characterId, out _);
        _baseline.TryRemove(characterId, out _);
    }

    /// <summary>Records the save-file state the live inventory was loaded from (login), so later web-side edits merge.</summary>
    public static void SetBaseline(ulong characterId, CharacterFileRecord record)
    {
        if (characterId == 0 || record == null)
        {
            return;
        }

        _savedVersion.TryRemove(characterId, out _);
        _baseline[characterId] = new InventorySnapshot
        {
            BagItems = record.BagItems ?? [],
            Resources = record.Resources ?? [],
            Crystite = record.Crystite,
            RedBeans = record.RedBeans,
        };
    }

    /// <summary>Applies file-side changes made since the baseline to the live inventory. Returns true when something changed.</summary>
    public static bool MergeExternalChanges(INetworkPlayer player, CharacterFileRecord record)
    {
        var inventory = player.Inventory;
        var fileState = new InventorySnapshot
        {
            BagItems = record.BagItems ?? [],
            Resources = record.Resources ?? [],
            Crystite = record.Crystite,
            RedBeans = record.RedBeans,
        };

        if (!_baseline.TryGetValue(player.CharacterId, out var baseline))
        {
            _baseline[player.CharacterId] = fileState; // first observation: nothing to merge
            return false;
        }

        bool changed = false;
        if (baseline.RedBeans.HasValue && fileState.RedBeans.HasValue && fileState.RedBeans != baseline.RedBeans && player.CharacterEntity != null)
        {
            long beans = (long)player.CharacterEntity.RedBeans + ((long)fileState.RedBeans.Value - baseline.RedBeans.Value);
            player.CharacterEntity.SetRedBeans((uint)Math.Clamp(beans, 0, uint.MaxValue));
            changed = true;
        }

        long crystiteDelta = (long)fileState.Crystite - baseline.Crystite;
        changed |= ApplyResourceDelta(inventory, 10, crystiteDelta);

        var baseRes = new Dictionary<uint, long>();
        foreach (var r in baseline.Resources)
        {
            baseRes[r.ItemSdbId] = baseRes.GetValueOrDefault(r.ItemSdbId) + r.Quantity;
        }

        var fileRes = new Dictionary<uint, long>();
        foreach (var r in fileState.Resources)
        {
            fileRes[r.ItemSdbId] = fileRes.GetValueOrDefault(r.ItemSdbId) + r.Quantity;
        }

        foreach (var id in new HashSet<uint>(baseRes.Keys.Concat(fileRes.Keys)))
        {
            if (id != 10)
            {
                changed |= ApplyResourceDelta(inventory, id, fileRes.GetValueOrDefault(id) - baseRes.GetValueOrDefault(id));
            }
        }

        var baseItems = new HashSet<ulong>(baseline.BagItems.Select(b => b.ItemId));
        var fileItems = new HashSet<ulong>(fileState.BagItems.Select(b => b.ItemId));
        foreach (var added in fileState.BagItems.Where(b => b.ItemId != 0 && !baseItems.Contains(b.ItemId) && b.ItemSdbId != 0))
        {
            if (!inventory.TryGetItem(added.ItemId, out _))
            {
                inventory.RegisterItem(added.ItemId, added.ItemSdbId, added.Durability ?? 1000, added.Modules?.ToArray());
                changed = true;
            }
        }

        foreach (var removed in baseItems.Where(id => !fileItems.Contains(id)))
        {
            changed |= inventory.RemoveItem(removed);
        }

        if (changed)
        {
            Logger.Information("InventoryAutosave: merged external inventory changes for {CharacterId:x}", player.CharacterId);
        }

        _baseline[player.CharacterId] = fileState;
        return changed;
    }

    private static bool ApplyResourceDelta(CharacterInventory inventory, uint sdbId, long delta)
    {
        if (delta > 0)
        {
            inventory.AddResource(sdbId, (uint)Math.Min(delta, uint.MaxValue));
            return true;
        }

        if (delta < 0)
        {
            uint have = inventory.GetResourceQuantity(sdbId);
            uint take = (uint)Math.Min(have, (ulong)(-delta));
            return take > 0 && inventory.ConsumeResource(sdbId, take);
        }

        return false;
    }

    private static bool TrySnapshot(INetworkPlayer player, out ulong characterId, out int version, out InventorySnapshot snapshot)
    {
        characterId = player?.CharacterId ?? 0;
        version = 0;
        snapshot = null;
        var inventory = player?.Inventory;
        // Only a fully logged-in character: a snapshot taken mid-login would persist a partial inventory.
        if (inventory == null || characterId == 0 || player.CharacterEntity == null || player.Status != IPlayer.PlayerStatus.Playing)
        {
            return false;
        }

        version = inventory.Version;
        // QA 2026-10-09: Red Beans are not part of the inventory version; a beans-only change used to be skipped.
        if (_savedVersion.TryGetValue(characterId, out var saved) && saved == version &&
            _savedBeans.TryGetValue(characterId, out var beans) && beans == player.CharacterEntity.RedBeans)
        {
            return false;
        }

        snapshot = inventory.CreateSnapshot();
        snapshot.RedBeans = player.CharacterEntity.RedBeans;
        return true;
    }

    private static bool Write(ulong characterId, int version, InventorySnapshot snapshot)
    {
        try
        {
            if (Writer(characterId, snapshot))
            {
                _savedVersion[characterId] = version;
                _savedBeans[characterId] = snapshot.RedBeans ?? 0;
                _baseline[characterId] = snapshot; // the file now holds exactly this state
                return true;
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "InventoryAutosave: save failed for {CharacterId:x}", characterId);
        }

        return false;
    }
}

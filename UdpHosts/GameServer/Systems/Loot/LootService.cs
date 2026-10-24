using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Entities.AreaVisualData;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using Serilog;

namespace GameServer.Systems.Loot;

public class LootService
{
    public const uint CrystiteSdbId = 10;
    private readonly IShard _shard;
    private readonly ILogger _logger;

    public LootService(IShard shard)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<LootService>();
    }

    public List<(uint SdbId, uint Quantity)> RollLootTable(uint lootTableId, int depth = 0)
    {
        var results = new List<(uint SdbId, uint Quantity)>();
        if (lootTableId == 0 || depth > 5)
        {
            return results;
        }

        var itemDists = SDBInterface.GetLootTableItemDist((ushort)lootTableId);
        var subTableDists = SDBInterface.GetLootTableSubTableDist((ushort)lootTableId);

        // Process sub-tables
        if (subTableDists != null && subTableDists.Count > 0)
        {
            foreach (var sub in subTableDists)
            {
                if (sub.SubtableId != 0 && (sub.Probability == 0 || Random.Shared.Next(1, 10001) <= sub.Probability))
                {
                    results.AddRange(RollLootTable(sub.SubtableId, depth + 1));
                }
            }
        }

        // Process direct items
        if (itemDists != null && itemDists.Count > 0)
        {
            foreach (var item in itemDists)
            {
                if (item.ItemdropId != 0 && (item.Probability == 0 || Random.Shared.Next(1, 10001) <= item.Probability))
                {
                    ushort min = Math.Max((ushort)1, item.MinQuantity);
                    ushort max = Math.Max(min, item.MaxQuantity);
                    uint qty = (uint)Random.Shared.Next(min, max + 1);
                    results.Add((item.ItemdropId, qty));
                }
            }
        }

        return results;
    }

    public List<(uint SdbId, uint Quantity)> GetAllLootTableItems(uint lootTableId, HashSet<uint> visited = null)
    {
        var results = new List<(uint SdbId, uint Quantity)>();
        if (lootTableId == 0) return results;

        visited ??= new HashSet<uint>();
        if (!visited.Add(lootTableId)) return results;

        var itemDists = SDBInterface.GetLootTableItemDist((ushort)lootTableId);
        var subTableDists = SDBInterface.GetLootTableSubTableDist((ushort)lootTableId);

        if (subTableDists != null && subTableDists.Count > 0)
        {
            foreach (var sub in subTableDists)
            {
                if (sub.SubtableId != 0)
                    results.AddRange(GetAllLootTableItems(sub.SubtableId, visited));
            }
        }

        if (itemDists != null && itemDists.Count > 0)
        {
            foreach (var item in itemDists)
            {
                if (item.ItemdropId != 0)
                    results.Add((item.ItemdropId, Math.Max(1u, item.MinQuantity)));
            }
        }
        return results;
    }

    public List<(uint SdbId, uint Quantity)> RollNpcLoot(CharacterEntity character)
    {
        var drops = new List<(uint SdbId, uint Quantity)>();
        if (character == null || character.IsPlayerControlled)
        {
            return drops;
        }

        var monster = SDBInterface.GetMonster(character.TypeId);
        if (monster != null)
        {
            if (monster.LootTableId != 0)
            {
                drops.AddRange(RollLootTable(monster.LootTableId));
            }

            if (monster.LootTable2Id != 0)
            {
                drops.AddRange(RollLootTable(monster.LootTable2Id));
            }
        }

        if (character.ExtraLootTables.Count > 0)
        {
            foreach (uint tableId in character.ExtraLootTables)
            {
                drops.AddRange(RollLootTable(tableId));
            }
        }

        // Guaranteed baseline monster reward (Crystite) if no other drops
        if (drops.Count == 0)
        {
            uint crystiteAmount = (uint)Random.Shared.Next(15, 45);
            drops.Add((CrystiteSdbId, crystiteAmount));
        }

        return drops;
    }

    public AreaVisualDataEntity DropLoot(Vector3 position, IEnumerable<(uint SdbId, uint Quantity)> items, uint lifetimeMs = 60_000)
    {
        var itemList = items.Where(i => i.SdbId != 0 && i.Quantity > 0).Take(AreaVisualDataEntity.MaxLootCount).ToList();
        if (itemList.Count == 0)
        {
            return null;
        }

        var avd = _shard.EntityMan.SpawnLootBatch(position, itemList, lifetimeMs);
        _logger.Information("Dropped {Count} loot item(s) at {Position} (AVD {EntityId})", itemList.Count, position, avd.EntityId);
        return avd;
    }

    public void Tick(double deltaTime, ulong currentTime, System.Threading.CancellationToken ct)
    {
        // Process time-gated components for this service
    }
}


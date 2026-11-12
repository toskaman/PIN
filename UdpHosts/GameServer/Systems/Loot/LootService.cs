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
    private const int MaxReportedTableProblems = 128;
    // The shipped client database reaches eight nested sub-table hops; keep a bound for malformed cycles.
    private const int MaxLootTableTraversalDepth = 8;
    private readonly IShard _shard;
    private readonly ILogger _logger;
    private readonly HashSet<(uint TableId, string Problem)> _reportedTableProblems = [];

    public LootService(IShard shard)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<LootService>();
    }

    public List<(uint SdbId, uint Quantity)> RollLootTable(uint lootTableId, int depth = 0)
    {
        return RollLootTable(lootTableId, depth, null);
    }

    private List<(uint SdbId, uint Quantity)> RollLootTable(uint lootTableId, int depth, uint? lootLevel)
    {
        var results = new List<(uint SdbId, uint Quantity)>();
        if (lootTableId == 0)
        {
            return results;
        }

        if (lootTableId > ushort.MaxValue || depth < 0 || depth > MaxLootTableTraversalDepth)
        {
            ReportTableProblem(lootTableId, "invalid traversal", $"ID exceeds the distribution key range or recursion depth is outside 0..{MaxLootTableTraversalDepth}");
            return results;
        }

        var table = SDBInterface.GetLootTable(lootTableId);
        if (table == null)
        {
            ReportTableProblem(lootTableId, "missing table", "No table header exists; no distribution is rolled");
            return results;
        }

        // The compensation package's reconstructed mode 0/2 policy is not proof of global retail semantics.
        // Preserve the existing independent-roll policy until each mode has an evidence-backed implementation.
        ReportTableProblem(lootTableId, "legacy roll policy", $"RollMode {table.RollMode} is not reconstructed; using the project's legacy independent /10000 rolls");

        var itemDists = SDBInterface.GetLootTableItemDist((ushort)lootTableId);
        var subTableDists = SDBInterface.GetLootTableSubTableDist((ushort)lootTableId);

        // Process sub-tables
        if (subTableDists != null && subTableDists.Count > 0)
        {
            foreach (var sub in subTableDists)
            {
                if (!IsLevelRangeEligible(sub.LevelRange, lootLevel, lootTableId))
                {
                    continue;
                }

                if (sub.SubtableId != 0 && (sub.Probability == 0 || Random.Shared.Next(1, 10001) <= sub.Probability))
                {
                    results.AddRange(RollLootTable(sub.SubtableId, depth + 1, lootLevel));
                }
            }
        }

        // Process direct items
        if (itemDists != null && itemDists.Count > 0)
        {
            foreach (var item in itemDists)
            {
                if (!IsLevelRangeEligible(item.LevelRange, lootLevel, lootTableId))
                {
                    continue;
                }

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
        bool hasConfiguredTable = monster != null && (monster.LootTableId != 0 || monster.LootTable2Id != 0);
        if (monster != null)
        {
            if (monster.LootTableId != 0)
            {
                drops.AddRange(RollLootTable(monster.LootTableId, 0, character.CurrentLevel));
            }

            if (monster.LootTable2Id != 0)
            {
                drops.AddRange(RollLootTable(monster.LootTable2Id, 0, character.CurrentLevel));
            }
        }

        if (character.ExtraLootTables.Count > 0)
        {
            foreach (uint tableId in character.ExtraLootTables)
            {
                hasConfiguredTable |= tableId != 0;
                drops.AddRange(RollLootTable(tableId, 0, character.CurrentLevel));
            }
        }

        // Explicit project policy for unconfigured monsters only. An empty roll from an assigned table
        // (or a missing assigned table) must not be silently converted into a guaranteed currency award.
        if (!hasConfiguredTable && drops.Count == 0)
        {
            uint crystiteAmount = (uint)Random.Shared.Next(15, 45);
            drops.Add((CrystiteSdbId, crystiteAmount));
        }

        return drops;
    }

    private bool IsLevelRangeEligible(ushort levelRange, uint? lootLevel, uint lootTableId)
    {
        if (levelRange == 0 || lootLevel == null)
        {
            return true;
        }

        var levelBand = SDBInterface.GetLevelBand(levelRange);
        if (levelBand == null)
        {
            ReportTableProblem(lootTableId, "missing level band", $"LevelRange {levelRange} has no LevelBand record; the distribution is skipped");
            return false;
        }

        if (levelBand.Min > levelBand.Max)
        {
            ReportTableProblem(lootTableId, "invalid level band", $"LevelRange {levelRange} has Min {levelBand.Min} greater than Max {levelBand.Max}; the distribution is skipped");
            return false;
        }

        return lootLevel.Value >= levelBand.Min && lootLevel.Value <= levelBand.Max;
    }

    private void ReportTableProblem(uint tableId, string problem, string detail)
    {
        lock (_reportedTableProblems)
        {
            if (_reportedTableProblems.Count >= MaxReportedTableProblems || !_reportedTableProblems.Add((tableId, problem)))
            {
                return;
            }

            _logger.Warning("Loot table {TableId}: {Problem}. {Detail}", tableId, problem, detail);
            if (_reportedTableProblems.Count == MaxReportedTableProblems)
            {
                _logger.Warning("Loot table diagnostics reached the per-service limit of {Limit}; further distinct table warnings are suppressed", MaxReportedTableProblems);
            }
        }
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


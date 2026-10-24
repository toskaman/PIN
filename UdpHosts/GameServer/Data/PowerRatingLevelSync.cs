using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbitems;

namespace GameServer.Data;

/// <summary>
/// AUDIT pass 10: level sync of the Power-Rating item attributes (dbitems::AttributeRange rows whose module_max is below
/// −1). −module_max is the value of one Power-Rating unit at the item's level, on one of two curves shared by every item:
/// the ability / weapon curve (level 40 = 12.40625, 45 = 16.10938, 50 = 20.84375, 55 = 26.875, 60 = 34.59375) and the
/// Health curve (40 = 60.40625, 45 = 86.1875, 50 = 122.25, 55 = 173). The retail capture 2016-11-15 (EffectiveLevel 30,
/// character levels 45 and 40) sends every such attribute as its units × the curve at level min(item level − 10,
/// EffectiveLevel + 15): level 45 → 35, 50 → 40, 55 → 45, 60 → 45 (Charge 2481.9, Behemoth 402.86, Thunderdome shield
/// 5801.1, Medical System 805.7, grenade 3992.8, gear health; CHARACTER_STATS_REPLAY.md: 137 of 137 values agree). The shift and the cap were
/// measured at one effective level only (approximation register).
/// </summary>
public static class PowerRatingLevelSync
{
    public const int ItemLevelShift = 10;
    public const int EffectiveLevelCap = 15;

    /// <summary>
    /// Attribute categories whose Power-Rating rows retail synced: 10003 (damage, healing, shields) and 10013 (Health).
    /// Health Regen (category 10052, Medical System 129056: −module_max 173) kept its item value (177.44 both unsynced and
    /// in retail); other categories were not observed and are left unsynced.
    /// </summary>
    public static readonly HashSet<uint> SyncedCategories = [10003, 10013];

    private static readonly object _lock = new();
    private static object _builtFrom;
    private static SortedDictionary<int, float> _abilityCurve = [];
    private static SortedDictionary<int, float> _healthCurve = [];

    /// <summary>True when the character is synced down (effective level known and below its level).</summary>
    public static bool IsSynced(int characterLevel, int effectiveLevel) => effectiveLevel > 0 && characterLevel > effectiveLevel;

    /// <summary>Multiplier of the row's value at the item level for a synced character (1 when not synced or not a Power-Rating row).</summary>
    public static float Factor(AttributeRange row, int itemLevel, int characterLevel, int effectiveLevel)
    {
        if (row == null || row.ModuleMax >= -1f || !IsSynced(characterLevel, effectiveLevel)
            || !SyncedCategories.Contains(SDBInterface.GetAttributeDefinition(row.AttributeId)?.AttributeCategory ?? 0))
        {
            return 1f;
        }

        EnsureCurves();
        float unit = -row.ModuleMax;
        if (!TryFindCurve(unit, itemLevel, out var curve, out var curveLevel))
        {
            return 1f;
        }

        int syncedLevel = Math.Max(1, Math.Min(Math.Min(itemLevel - ItemLevelShift, effectiveLevel + EffectiveLevelCap), curveLevel));
        if (syncedLevel >= curveLevel)
        {
            return 1f;
        }

        var at = curve.Where(kv => kv.Key <= syncedLevel).Select(kv => kv.Value).DefaultIfEmpty(0f).Last();
        return at > 0f && at < unit ? at / unit : 1f;
    }

    /// <summary>The curve values (research / tests).</summary>
    public static (IReadOnlyDictionary<int, float> Ability, IReadOnlyDictionary<int, float> Health) Curves()
    {
        EnsureCurves();
        return (_abilityCurve, _healthCurve);
    }

    private static bool Same(float a, float b) => Math.Abs(a - b) <= 0.002f * Math.Max(1f, b);

    private static bool TryFindCurve(float unit, int itemLevel, out SortedDictionary<int, float> curve, out int curveLevel)
    {
        foreach (var c in new[] { _abilityCurve, _healthCurve })
        {
            if (c.TryGetValue(itemLevel, out var v) && Same(unit, v))
            {
                curve = c;
                curveLevel = itemLevel;
                return true;
            }
        }

        // rows whose module_max belongs to another level than the item's (a few level-65 items carry the level-40 unit)
        foreach (var c in new[] { _abilityCurve, _healthCurve })
        {
            foreach (var (level, v) in c)
            {
                if (Same(unit, v))
                {
                    curve = c;
                    curveLevel = level;
                    return true;
                }
            }
        }

        curve = null;
        curveLevel = 0;
        return false;
    }

    private static void EnsureCurves()
    {
        var table = SDBInterface.GetAttributeRangeTable();
        lock (_lock)
        {
            if (ReferenceEquals(table, _builtFrom))
            {
                return;
            }

            var ability = new Dictionary<int, Dictionary<float, int>>();
            var health = new Dictionary<int, Dictionary<float, int>>();
            foreach (var row in table?.Values ?? Enumerable.Empty<AttributeRange>())
            {
                if (row.ModuleMax >= -1f)
                {
                    continue;
                }

                int level = SDBInterface.GetRootItem(row.ItemId)?.Level ?? 0;
                if (level == 0)
                {
                    continue;
                }

                // the Health curve is read from Health Regen (7), which uses no other unit; Health (6) rows also carry
                // other curves (level 55: 173, 2442, 7272)
                var target = row.AttributeId == 7 ? health : row.AttributeId == 6 ? null : ability;
                if (target == null)
                {
                    continue;
                }

                if (!target.TryGetValue(level, out var counts))
                {
                    target[level] = counts = [];
                }

                counts[-row.ModuleMax] = counts.GetValueOrDefault(-row.ModuleMax) + 1;
            }

            _abilityCurve = Monotonic(ability);
            _healthCurve = Monotonic(health);
            _builtFrom = table;
        }
    }

    // the most common unit per level; levels that break the rising curve (level-1 items carrying other levels' units) are dropped
    private static SortedDictionary<int, float> Monotonic(Dictionary<int, Dictionary<float, int>> counts)
    {
        var result = new SortedDictionary<int, float>();
        float last = float.MaxValue;
        foreach (var (level, c) in counts.OrderByDescending(kv => kv.Key))
        {
            var v = c.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
            if (v < last)
            {
                result[level] = v;
                last = v;
            }
        }

        return result;
    }
}

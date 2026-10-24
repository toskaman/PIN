using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB;

namespace GameServer.Systems.Transactions;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): server-authoritative perk loadout rules, taken from the installed
/// prod-1962 client and SDB instead of trusting the POST body.
/// <list type="bullet">
/// <item>Perk cost = <c>dbitems::PerkPointCategory.cost</c> of the perk's <c>perk_cost_category</c> (1/3/6/9).</item>
/// <item>Perk pool ("bandwidth") = sum of <c>dbitems::FrameProgressionLevel.perk_points_gain</c> for levels 1..frame level.
///   Rows 10..50 give 1 point, so level 30 gives 21 - the PerkBandwidth observed for the level-30 character of
///   the 2016-11-15 retail capture.</item>
/// <item><c>PerkSelection.lua</c>: at most <see cref="MaxSlottedPerks"/> perks and no more than the pool; only perks with
///   cost &gt; 0 are listed; a perk with a <c>prereq_perk_id</c> cannot be dropped into a slot.</item>
/// </list>
/// </summary>
public static class PerkLoadoutRules
{
    /// <summary><c>c_MAX_SLOTTED_PERKS</c> in PerkSelection.lua.</summary>
    public const int MaxSlottedPerks = 10;

    public static uint BandwidthForLevel(uint level)
    {
        uint total = 0;
        for (uint l = 1; l <= level; l++)
        {
            total += (uint)(SDBInterface.GetFrameProgressionLevel(l)?.PerkPointsGain ?? 0);
        }

        return total;
    }

    /// <summary>Point cost of a perk, or null when the perk is not a slottable SDB perk module.</summary>
    public static uint? PerkCost(uint perkId)
    {
        var perk = SDBInterface.GetPerkModule(perkId);
        if (perk == null)
        {
            return null;
        }

        var category = SDBInterface.GetPerkPointCategory(perk.PerkCostCategory);
        return category?.Cost;
    }

    public static TransactionResult Validate(IReadOnlyCollection<uint> perks, uint frameLevel)
    {
        if (perks == null)
        {
            return TransactionResult.Fail("ERR_PERK_INVALID", "No perk list.");
        }

        if (perks.Count != perks.Distinct().Count())
        {
            return TransactionResult.Fail("ERR_PERK_DUPLICATE", "A perk is slotted twice.");
        }

        uint pool = BandwidthForLevel(frameLevel);
        int maxSlots = (int)Math.Min(MaxSlottedPerks, pool);
        if (perks.Count > maxSlots)
        {
            return TransactionResult.Fail("ERR_PERK_SLOTS", $"{perks.Count} perks exceed the {maxSlots} available slots.");
        }

        uint used = 0;
        foreach (var perkId in perks)
        {
            var cost = PerkCost(perkId);
            if (cost is null or 0)
            {
                return TransactionResult.Fail("ERR_PERK_UNKNOWN", $"Perk {perkId} is not a slottable perk.");
            }

            if (SDBInterface.GetPerkModule(perkId)?.PrereqPerkId is > 0)
            {
                return TransactionResult.Fail("ERR_PERK_PREREQ", $"Perk {perkId} cannot be slotted.");
            }

            used += cost.Value;
        }

        if (used > pool)
        {
            return TransactionResult.Fail("ERR_PERK_POINTS", $"{used} perk points exceed the pool of {pool}.");
        }

        return TransactionResult.Ok($"{used}/{pool} perk points");
    }
}

/// <summary>Garage slot unlock rules (prod-1962).</summary>
public static class SlotUnlockRules
{
    /// <summary>
    /// The installed prod-1962 garage (<c>PaperdollSlotting.lua</c>) locks a slot only by
    /// <c>Game.RequiredLevelForSlot(slotId)</c> against the frame level; the older XP-purchase unlock flow in
    /// <c>BattleframeGarage.lua</c> is commented out ("don't LoadoutSlotter.Anything() anymore") and the slot
    /// certificates 756-764 all have <c>xp_value</c> 0. Unlocking therefore spends nothing: it succeeds exactly
    /// when the frame has reached <c>dbitems::LoadoutSlot.level_requirement</c>.
    /// </summary>
    public static TransactionResult CanUnlock(uint slotId, uint frameLevel)
    {
        var slot = SDBInterface.GetLoadoutSlot(slotId);
        if (slot == null)
        {
            return TransactionResult.Fail("ERR_SLOT_UNKNOWN", $"Unknown loadout slot {slotId}.");
        }

        return frameLevel >= slot.LevelRequirement
            ? TransactionResult.Ok($"Slot {slot.Name} available at level {slot.LevelRequirement}.")
            : TransactionResult.Fail("ERR_SLOT_LEVEL", $"Slot {slot.Name} requires frame level {slot.LevelRequirement}.");
    }
}

/// <summary>
/// Item repair rules (GSS RepairRequest and the Sinvironment HTTP repair route).
/// <para>
/// Round 6 (2026-09-28): the exact prod-1962 client formula, recovered from <c>FirefallClient.exe</c>
/// (<c>Game.GetItemRepairCost</c> → <c>0x173b790</c> / <c>0x173b860</c>, see
/// research/testing/ROUND6_RESEARCH_20260928.md) with the values of SDB <c>dbconfig::ConsoleVariable</c>.
/// The garage shows the player this exact number, so the server now debits what the client displays.
/// </para>
/// </summary>
public static class RepairRules
{
    /// <summary>DURABILITY_MAX in lib_DurabilityBar.lua / RepairShop.lua.</summary>
    public const ushort MaxDurability = 1000;

    /// <summary>SDB cvar <c>blueprint.cu.repairBase</c>.</summary>
    public const float RepairBase = 100f;

    /// <summary>SDB cvar <c>blueprint.cu.repairModifier</c>.</summary>
    public const float RepairModifier = 0.053f;

    /// <summary>SDB cvar <c>blueprint.cu.level.LinearGrowth</c>.</summary>
    public const float LevelLinearGrowth = 0.5f;

    /// <summary>SDB cvar <c>blueprint.cu.level.MultGrowth</c>.</summary>
    public const float LevelMultGrowth = 0.06f;

    /// <summary><c>dbitems::Resource_Types[3681].blueprint_quantity_mod</c> - Crystite (item_subtype 3681), the cost item.</summary>
    public const float CrystiteConversion = 1.8f;

    /// <summary>SDB cvars <c>blueprint.cu.quality.*</c> indexed by RootItem.quality (Salvage..Legendary).</summary>
    private static readonly float[] QualityMultiplier = [1f, 1f, 2f, 5f, 10f, 100f];

    /// <summary>
    /// Index of the engine's item type table (RootItem.type): 1 Weapon, 4 AbilityModule, 10 FrameModule, 21 ItemModule are
    /// set in the SDB; every other type keeps the cvar registration default of 1.
    /// </summary>
    private static float TypeMultiplier(byte type) => type switch
    {
        1 => 3f,
        4 => 2f,
        10 => 2f,
        21 => 1f,
        _ => 1f,
    };

    /// <summary>Crystite units (CU) of an item: quality × type × level growth; 0 outside the engine tables.</summary>
    public static float CrystiteUnits(byte type, byte quality, byte level)
    {
        if (type > 24 || quality > 5)
        {
            return 0f;
        }

        float growth = 1f;
        for (int i = 1; i < level; i++)
        {
            growth = (growth * (1f + LevelMultGrowth)) + LevelLinearGrowth;
        }

        return QualityMultiplier[quality] * TypeMultiplier(type) * growth;
    }

    /// <summary>Cost to repair <paramref name="sdbId"/> from <paramref name="durability"/> to full, in Crystite.</summary>
    public static uint Cost(uint sdbId, ushort durability)
    {
        if (durability >= MaxDurability)
        {
            return 0u;
        }

        var root = SDBInterface.GetRootItem(sdbId);
        return CostFromUnits(root == null ? 0f : CrystiteUnits(root.Type, root.Quality, root.RequiredLevel), durability);
    }

    /// <summary>The client's cost step for an item worth <paramref name="crystiteUnits"/> CU.</summary>
    public static uint CostFromUnits(float crystiteUnits, ushort durability)
    {
        if (durability >= MaxDurability)
        {
            return 0u;
        }

        float cu = crystiteUnits;
        float damageFraction = 1f - (durability / (float)MaxDurability);
        float cost = ((CrystiteConversion * cu * RepairModifier) + RepairBase) * damageFraction;
        int rounded = (int)(cost >= 0f ? cost + 0.5f : cost - 0.5f);
        return (uint)Math.Max(1, rounded);
    }
}

public readonly record struct TransactionResult(bool Success, string Code, string Message)
{
    /// <summary>Optional numeric results for the caller (e.g. Credits received, remaining allowance).</summary>
    public IReadOnlyDictionary<string, long>? Values { get; init; }

    public static TransactionResult Ok(string message = "OK") => new(true, "OK", message);

    public static TransactionResult Fail(string code, string message) => new(false, code, message);
}

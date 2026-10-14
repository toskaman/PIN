#nullable enable
using System;
using System.Collections.Generic;

namespace Shared.Common.ClassicCrafting;

/// <summary>
/// The five raw resource families of the 2013 open beta (0.7.x / 0.8.x) crafting economy.
/// </summary>
public enum ResourceFamily
{
    Ceramics,
    Polymers,
    Metals,
    Carbons,
    Biomaterials
}

/// <summary>
/// The three fitting budgets a battleframe had to satisfy when equipping crafted gear.
/// </summary>
public enum FittingConstraint
{
    Cores,
    Power,
    Mass
}

/// <summary>
/// The fifteen resource variants: three per family, one per fitting constraint.
/// </summary>
public enum ResourceVariant
{
    CeramicInsulators,
    CeramicDielectrics,
    CeramicComposites,
    ElectroactivePolymers,
    ConductivePolymers,
    HiStrengthPolymers,
    ComputationalMetals,
    ConductiveMetals,
    HiTensileMetals,
    ElectroactiveCarbon,
    EnergizedCarbon,
    CarbonComposites,
    BioOrganicSmartgels,
    BioactiveCompounds,
    BioOrganicStintergels
}

public class VariantMetadata
{
    public ResourceVariant Variant { get; init; }

    public string Name { get; init; } = string.Empty;

    public ResourceFamily Family { get; init; }

    public FittingConstraint PrimaryConstraint { get; init; }

    /// <summary>
    /// The resource item this variant is stored as in the player's inventory. The 1.7 client no
    /// longer ships the 2013 resource items, so each classic variant is carried by a resource id
    /// that does exist in the shipped SDB (see ClassicCraftingEngine.VariantForResourceId).
    /// </summary>
    public uint ResourceItemId { get; init; }
}

/// <summary>
/// The four attributes every 0.7/0.8 resource carried. Purity drove the yield when refining the raw
/// resource at the nanoprinter; Mass, Power and Cores fed the crafted item's fitting cost and stats.
/// Each value is on the classic 1-1000 scale.
/// </summary>
public class ClassicResourceAttributes
{
    public uint Purity { get; set; }

    public uint Mass { get; set; }

    public uint Power { get; set; }

    public uint Cores { get; set; }

    public uint Get(FittingConstraint constraint)
    {
        return constraint switch
        {
            FittingConstraint.Mass => Mass,
            FittingConstraint.Power => Power,
            _ => Cores
        };
    }

    public void Set(FittingConstraint constraint, uint value)
    {
        switch (constraint)
        {
            case FittingConstraint.Mass:
                Mass = value;
                break;
            case FittingConstraint.Power:
                Power = value;
                break;
            default:
                Cores = value;
                break;
        }
    }

    public ClassicResourceAttributes Clone() => new() { Purity = Purity, Mass = Mass, Power = Power, Cores = Cores };
}

public class ClassicRawResource
{
    public ResourceVariant Variant { get; set; }

    /// <summary>
    /// 1 - 1000. In the original system this is not an independent value: it is the resource's
    /// primary attribute, the one matching its variant's fitting constraint.
    /// </summary>
    public uint QualityLevel { get; set; }

    /// <summary>1 - 1000. Kept for convenience; mirrors <see cref="Attributes"/>.Purity.</summary>
    public uint Purity { get; set; }

    public uint Quantity { get; set; }

    /// <summary>The full four-attribute profile, when it is known.</summary>
    public ClassicResourceAttributes Attributes { get; set; } = new();
}

public class ClassicRefinedResource
{
    public ResourceVariant Variant { get; set; }

    public uint QualityLevel { get; set; }

    public uint Quantity { get; set; }
}

public class RefineResult
{
    public bool Success { get; set; }

    public uint RefinedQuantity { get; set; }

    public uint CrystiteHybridsAwarded { get; set; }

    public uint CrystiteCost { get; set; }

    public string Message { get; set; } = string.Empty;
}

public class ClassicSubComponent
{
    public uint ComponentId { get; set; }

    public string Name { get; set; } = string.Empty;

    public uint QualityLevel { get; set; }

    public FittingConstraint Bias { get; set; }
}

/// <summary>
/// One ingredient of a nanoprint. <see cref="IsResource"/> tells the two kinds of input apart:
/// an item input names a concrete inventory item (Iron Bars, Copper Wiring), a resource input
/// names a resource family from dbitems::Resource_Types (Metals, Biomaterials).
/// </summary>
public class NanoprintIngredient
{
    /// <summary>Item SdbId for an item input, Resource_Types id for a resource input.</summary>
    public uint SdbId { get; set; }

    public string Name { get; set; } = string.Empty;

    public uint Quantity { get; set; }

    public bool IsResource { get; set; }

    /// <summary>Resource inputs only: false when the blueprint accepts a substitute.</summary>
    public bool IsRequired { get; set; } = true;
}

public class NanoprintDefinition
{
    public uint NanoprintId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>1 - 4.</summary>
    public uint Stage { get; set; }

    public string Category { get; set; } = string.Empty;

    public uint OutputItemSdbId { get; set; }

    public uint BaseCraftDurationSeconds { get; set; }

    public uint BaseCrystiteCost { get; set; }

    public List<uint> RequiredSubComponentIds { get; set; } = [];

    /// <summary>
    /// dbitems::Blueprint_Types row: 1 Upgrade, 2 Research, 3 Nanotemplate, 4 Master Crafting,
    /// 5 Resource Blending, 6 Refining. 0 for the built-in fallback prints.
    /// </summary>
    public byte BlueprintType { get; set; }

    /// <summary>How many of this print the printer would run at once. Real queue depth.</summary>
    public byte MaxParallel { get; set; } = 1;

    /// <summary>The research blueprint that must be completed first, or 0.</summary>
    public uint ResearchBlueprintId { get; set; }

    /// <summary>The real ingredient list, crystite excluded (that is BaseCrystiteCost).</summary>
    public List<NanoprintIngredient> Ingredients { get; set; } = [];

    /// <summary>True when this definition came from the client's own blueprint tables.</summary>
    public bool FromClientData { get; set; }

    /// <summary>
    /// True for a piece of 1.7 gear brought into the classic printer: the item, its name and its
    /// progression tier are the client's, but the crystite price, the build time and the resource
    /// requirement are the open beta's own curve rather than anything extracted from the DB.
    /// </summary>
    public bool IsDerived { get; set; }

    /// <summary>The character level the item is meant for, when the client states one.</summary>
    public uint RequiredLevel { get; set; }
}

public class ClassicResearchCost
{
    public uint CrystiteCost { get; set; }

    public uint ResearchPointsCost { get; set; }

    public uint CreatureDnaCost { get; set; }

    public uint ChosenTechCost { get; set; }
}

public class ClassicResearchResult
{
    public bool Success { get; set; }

    public uint NanoprintId { get; set; }

    public string NanoprintName { get; set; } = string.Empty;

    public uint Stage { get; set; }

    public ClassicResearchCost ConsumedCost { get; set; } = new();

    public string Message { get; set; } = string.Empty;
}

public class CraftedItemStats
{
    public double BaseDamage { get; set; }

    public double SplashRadius { get; set; }

    public double FireRate { get; set; }

    public uint ClipSize { get; set; }

    public double Mass { get; set; }

    public double PowerDrain { get; set; }

    public double CpuCost { get; set; }
}

public class CraftedItemInstance
{
    public Guid ItemGuid { get; set; } = Guid.NewGuid();

    public uint TemplateSdbId { get; set; }

    public string ItemName { get; set; } = string.Empty;

    public ulong CraftedByCharacterId { get; set; }

    public DateTime CraftTimestampUtc { get; set; } = DateTime.UtcNow;

    public uint QualityLevel { get; set; }

    public uint MaxDurability { get; set; } = 1000;

    public uint CurrentDurability { get; set; } = 1000;

    public uint RepairPoolRemaining { get; set; } = 5000;

    public CraftedItemStats CalculatedStats { get; set; } = new();

    public List<ClassicSubComponent> SubComponents { get; set; } = [];
}

public class RepairResult
{
    public bool Success { get; set; }

    public uint RestoredDurability { get; set; }

    public uint CurrentDurability { get; set; }

    public uint RemainingRepairPool { get; set; }

    public uint CrystiteCost { get; set; }

    public bool IsPermanentlyBroken { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Result of checking a crafted item against a battleframe's fitting budgets.
/// </summary>
public class FittingCheckResult
{
    public bool Fits { get; set; }

    public double PowerUsed { get; set; }

    public double MassUsed { get; set; }

    public double CoresUsed { get; set; }

    /// <summary>
    /// Equipment Resource Pool, introduced in 0.8: Mass and Power share a single budget worth 75% of
    /// the frame's combined Mass and Power capacity, so a frame cannot be maxed on both at once.
    /// </summary>
    public double EquipmentResourcePoolUsed { get; set; }

    public double EquipmentResourcePoolCapacity { get; set; }

    public bool WithinEquipmentResourcePool { get; set; }

    public string Message { get; set; } = string.Empty;
}

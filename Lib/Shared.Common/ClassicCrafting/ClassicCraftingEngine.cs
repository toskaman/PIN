#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Shared.Common.ClassicCrafting;

/// <summary>
/// The 2013 open beta (0.7.x / 0.8.x) crafting engine: quality-level driven procedural item
/// generation, purity-based refining, fitting budgets and finite durability.
///
/// This lives in Shared.Common deliberately. It used to exist only inside WebHost.InGameApi, where
/// the game client could never reach it, while the client's own fabrication messages were served by
/// a completely separate prod-1962 path in GameServer (BUG-0078). Both now use this one engine.
/// </summary>
public static class ClassicCraftingEngine
{
    /// <summary>Quality level and purity are both on the classic 1-1000 scale.</summary>
    public const uint MinQualityLevel = 1;

    public const uint MaxQualityLevel = 1000;

    /// <summary>
    /// Display names for these 15 variants. Historically each carried its authentic 0.7/0.8 open-beta
    /// name (confirmed against community docs of the era), but 8 of the ResourceItemIds below are the
    /// SAME numeric ids already used by real retail (1.7) ore/mineral items that ResourceVeinService/
    /// Thumper actually distribute (see research/SDB_RESOURCE_NODE_TYPES.md, a real dump of
    /// dbzonemetadata::ResourceNodeType/ResourceNodeTypeResource). Verified 22/09 (see
    /// claude project doc thumper-resource-verification.md): 30404=Useless Dirt, 86668=Iron Ore,
    /// 86670=Tungsten Ore, 86671=Titanium Ore, 86674=Uranium Ore, 86621=Dark Crystite,
    /// 82628=Melded Crystite, 86679=Chitin Fibers (research/ITEM_ACQUISITION_GRAPH.md:16915).
    /// Names below were corrected to match so the bag and the craft screen show the same word for the
    /// same item id, instead of the old fictional name. The ids themselves were kept (not remapped).
    /// Note: 30404's real name conflicts between two internal research docs ("Useless Dirt" per the
    /// SDB node-type dump vs. "Biotite" per RESOURCE_MASTER_MATRIX.md) — the node-type dump was
    /// preferred as the more authoritative (directly generated) source; unresolved if this matters.
    ///
    /// UPDATE 22/09: the 4 variants that were actually required by live crafts but had ZERO
    /// thumping source (86669, 86672, 86676, 86678) now have a vein via 4 SYNTHETIC (non-SDB) node
    /// types added to ResourceVeinService.PredefinedVeins (900101-900104) — there is no real
    /// 0.7/0.8 source for where these 4 belong, so their zone placement is a reasoned design
    /// choice, not a verified fact; see claude project doc thumper-resource-verification.md.
    ///
    /// UPDATE 22/09 (2): the remaining 7 ids that had no evidence anywhere in this repo (86669,
    /// 86672, 86673, 86675, 86676, 86677, 86678) were resolved by adding a new test,
    /// ClassicVariantIdentityCheckTests, that reads dbitems::RootItem directly for each of the 15
    /// variant ids and resolves its real name via dblocalization::LocalizedText — see
    /// research/CLASSIC_VARIANT_ROOTITEM_IDENTITY_CHECK.md for the raw table (Type/ItemSubtype/
    /// StackSize/Level/Quality/TierId included). All 15 are now confirmed real retail items; the
    /// previous 8 corrections were independently reconfirmed exact by this same test. The 7 names
    /// below were corrected the same way as the first 8: 86669=Tungsten Bars, 86672=Titanium Bars,
    /// 86673=Uranium Rods, 86675=Steel Plating, 86676=Tungsten Plating, 86677=Uranium Cells,
    /// 86678=Titanium Plating. Of these, 86673/86675/86677 are currently unused by any live craft
    /// (0 resourceInputs reference them in nanoprints.json) and have no vein either — corrected for
    /// consistency/future-proofing, not because anything currently needs them.
    /// </summary>
    private static readonly Dictionary<ResourceVariant, VariantMetadata> VariantRegistry = new()
    {
        { ResourceVariant.CeramicInsulators, new VariantMetadata { Variant = ResourceVariant.CeramicInsulators, Name = "Useless Dirt", Family = ResourceFamily.Ceramics, PrimaryConstraint = FittingConstraint.Cores, ResourceItemId = 30404 } },
        { ResourceVariant.CeramicDielectrics, new VariantMetadata { Variant = ResourceVariant.CeramicDielectrics, Name = "Iron Ore", Family = ResourceFamily.Ceramics, PrimaryConstraint = FittingConstraint.Power, ResourceItemId = 86668 } },
        { ResourceVariant.CeramicComposites, new VariantMetadata { Variant = ResourceVariant.CeramicComposites, Name = "Tungsten Ore", Family = ResourceFamily.Ceramics, PrimaryConstraint = FittingConstraint.Mass, ResourceItemId = 86670 } },
        { ResourceVariant.ElectroactivePolymers, new VariantMetadata { Variant = ResourceVariant.ElectroactivePolymers, Name = "Titanium Ore", Family = ResourceFamily.Polymers, PrimaryConstraint = FittingConstraint.Cores, ResourceItemId = 86671 } },
        { ResourceVariant.ConductivePolymers, new VariantMetadata { Variant = ResourceVariant.ConductivePolymers, Name = "Uranium Ore", Family = ResourceFamily.Polymers, PrimaryConstraint = FittingConstraint.Power, ResourceItemId = 86674 } },
        { ResourceVariant.HiStrengthPolymers, new VariantMetadata { Variant = ResourceVariant.HiStrengthPolymers, Name = "Dark Crystite", Family = ResourceFamily.Polymers, PrimaryConstraint = FittingConstraint.Mass, ResourceItemId = 86621 } },
        { ResourceVariant.ComputationalMetals, new VariantMetadata { Variant = ResourceVariant.ComputationalMetals, Name = "Melded Crystite", Family = ResourceFamily.Metals, PrimaryConstraint = FittingConstraint.Cores, ResourceItemId = 82628 } },
        { ResourceVariant.ConductiveMetals, new VariantMetadata { Variant = ResourceVariant.ConductiveMetals, Name = "Tungsten Bars", Family = ResourceFamily.Metals, PrimaryConstraint = FittingConstraint.Power, ResourceItemId = 86669 } },
        { ResourceVariant.HiTensileMetals, new VariantMetadata { Variant = ResourceVariant.HiTensileMetals, Name = "Titanium Bars", Family = ResourceFamily.Metals, PrimaryConstraint = FittingConstraint.Mass, ResourceItemId = 86672 } },
        { ResourceVariant.ElectroactiveCarbon, new VariantMetadata { Variant = ResourceVariant.ElectroactiveCarbon, Name = "Uranium Rods", Family = ResourceFamily.Carbons, PrimaryConstraint = FittingConstraint.Cores, ResourceItemId = 86673 } },
        { ResourceVariant.EnergizedCarbon, new VariantMetadata { Variant = ResourceVariant.EnergizedCarbon, Name = "Steel Plating", Family = ResourceFamily.Carbons, PrimaryConstraint = FittingConstraint.Power, ResourceItemId = 86675 } },
        { ResourceVariant.CarbonComposites, new VariantMetadata { Variant = ResourceVariant.CarbonComposites, Name = "Tungsten Plating", Family = ResourceFamily.Carbons, PrimaryConstraint = FittingConstraint.Mass, ResourceItemId = 86676 } },
        { ResourceVariant.BioOrganicSmartgels, new VariantMetadata { Variant = ResourceVariant.BioOrganicSmartgels, Name = "Uranium Cells", Family = ResourceFamily.Biomaterials, PrimaryConstraint = FittingConstraint.Cores, ResourceItemId = 86677 } },
        { ResourceVariant.BioactiveCompounds, new VariantMetadata { Variant = ResourceVariant.BioactiveCompounds, Name = "Titanium Plating", Family = ResourceFamily.Biomaterials, PrimaryConstraint = FittingConstraint.Power, ResourceItemId = 86678 } },
        { ResourceVariant.BioOrganicStintergels, new VariantMetadata { Variant = ResourceVariant.BioOrganicStintergels, Name = "Chitin Fibers", Family = ResourceFamily.Biomaterials, PrimaryConstraint = FittingConstraint.Mass, ResourceItemId = 86679 } }
    };

    /// <summary>
    /// The fallback catalogue: five hand-written prints, used only when the generated catalogue
    /// (see NanoprintCatalogLoader) is missing, so the panel is never empty on a machine that has
    /// no Firefall client installed.
    /// </summary>
    private static readonly Dictionary<uint, NanoprintDefinition> BuiltInNanoprints = new()
    {
        { 90010, new NanoprintDefinition { NanoprintId = 90010, Name = "Stage I Plasma Cannon", Stage = 1, Category = "Weapons", OutputItemSdbId = 9010, BaseCraftDurationSeconds = 600, BaseCrystiteCost = 250, RequiredSubComponentIds = [9001, 9002] } },
        { 90011, new NanoprintDefinition { NanoprintId = 90011, Name = "Stage I Heavy Plasma MG", Stage = 1, Category = "Weapons", OutputItemSdbId = 9011, BaseCraftDurationSeconds = 600, BaseCrystiteCost = 250, RequiredSubComponentIds = [9001, 9003] } },
        { 90020, new NanoprintDefinition { NanoprintId = 90020, Name = "Stage II Plasma Cannon", Stage = 2, Category = "Weapons", OutputItemSdbId = 9020, BaseCraftDurationSeconds = 1800, BaseCrystiteCost = 1000, RequiredSubComponentIds = [9001, 9002, 9003] } },
        { 90030, new NanoprintDefinition { NanoprintId = 90030, Name = "Stage III Afterburner", Stage = 3, Category = "Abilities", OutputItemSdbId = 9030, BaseCraftDurationSeconds = 7200, BaseCrystiteCost = 5000, RequiredSubComponentIds = [9002, 9004] } },
        { 90040, new NanoprintDefinition { NanoprintId = 90040, Name = "Stage IV Mastercraft Core", Stage = 4, Category = "Cores", OutputItemSdbId = 9040, BaseCraftDurationSeconds = 28800, BaseCrystiteCost = 20000, RequiredSubComponentIds = [9003, 9004] } }
    };

    /// <summary>
    /// The live catalogue. Built once, from the client's real blueprint data when it is available
    /// and from <see cref="BuiltInNanoprints"/> otherwise.
    /// </summary>
    private static readonly Lazy<Dictionary<uint, NanoprintDefinition>> LazyCatalog = new(BuildCatalog);

    private static Dictionary<uint, NanoprintDefinition> NanoprintCatalog => LazyCatalog.Value;

    private static readonly ConcurrentDictionary<Guid, CraftedItemInstance> ItemStore = new();
    private static readonly ConcurrentDictionary<ulong, HashSet<uint>> CharacterUnlockedNanoprints = new();

    public static IReadOnlyDictionary<ResourceVariant, VariantMetadata> GetAllVariants() => VariantRegistry;

    public static IReadOnlyDictionary<uint, NanoprintDefinition> GetAllNanoprints() => NanoprintCatalog;

    /// <summary>True when the catalogue came from the client's own blueprint tables.</summary>
    public static bool CatalogIsFromClientData { get; private set; }

    private static Dictionary<uint, NanoprintDefinition> BuildCatalog()
    {
        // The five open beta reference prints stay in the catalogue - they are the Stage I to IV
        // research chain the classic printer was built around - and the client's own blueprints
        // are merged on top of them, winning any collision.
        var catalog = new Dictionary<uint, NanoprintDefinition>(BuiltInNanoprints);

        var loaded = NanoprintCatalogLoader.Load();
        CatalogIsFromClientData = loaded.Count > 0;

        foreach (var definition in loaded)
        {
            catalog[definition.NanoprintId] = definition;
        }

        return catalog;
    }

    public static VariantMetadata GetVariantMetadata(ResourceVariant variant) => VariantRegistry[variant];

    /// <summary>
    /// Maps an inventory resource item back to the classic variant it carries, or null when the
    /// resource is not part of the classic economy (crystite, quest items, ...).
    /// </summary>
    public static VariantMetadata? VariantForResourceId(uint resourceItemId)
    {
        foreach (var metadata in VariantRegistry.Values)
        {
            if (metadata.ResourceItemId == resourceItemId)
            {
                return metadata;
            }
        }

        return null;
    }

    public static ClassicResearchCost GetResearchCostForStage(uint stage)
    {
        return stage switch
        {
            1 => new ClassicResearchCost { CrystiteCost = 100, ResearchPointsCost = 50, CreatureDnaCost = 0, ChosenTechCost = 0 },
            2 => new ClassicResearchCost { CrystiteCost = 500, ResearchPointsCost = 250, CreatureDnaCost = 5, ChosenTechCost = 0 },
            3 => new ClassicResearchCost { CrystiteCost = 2500, ResearchPointsCost = 1000, CreatureDnaCost = 0, ChosenTechCost = 2 },
            4 => new ClassicResearchCost { CrystiteCost = 10000, ResearchPointsCost = 5000, CreatureDnaCost = 0, ChosenTechCost = 5 },
            _ => new ClassicResearchCost { CrystiteCost = 500, ResearchPointsCost = 250, CreatureDnaCost = 0, ChosenTechCost = 0 }
        };
    }

    public static HashSet<uint> GetUnlockedNanoprints(ulong characterId)
    {
        return CharacterUnlockedNanoprints.GetOrAdd(characterId, _ =>
        {
            var defaultSet = new HashSet<uint>();
            foreach (var kvp in NanoprintCatalog.Where(n => n.Value.Stage == 1))
            {
                defaultSet.Add(kvp.Key);
            }

            return defaultSet;
        });
    }

    public static bool IsNanoprintUnlocked(ulong characterId, uint nanoprintId)
    {
        if (NanoprintCatalog.TryGetValue(nanoprintId, out var def) && def.Stage == 1)
        {
            return true;
        }

        return GetUnlockedNanoprints(characterId).Contains(nanoprintId);
    }

    public static ClassicResearchResult ResearchNanoprint(ulong characterId, uint nanoprintId)
    {
        if (!NanoprintCatalog.TryGetValue(nanoprintId, out var def))
        {
            return new ClassicResearchResult
            {
                Success = false,
                NanoprintId = nanoprintId,
                Message = $"Nanoprint ID {nanoprintId} does not exist in catalog."
            };
        }

        var unlocked = GetUnlockedNanoprints(characterId);
        if (unlocked.Contains(nanoprintId))
        {
            return new ClassicResearchResult
            {
                Success = true,
                NanoprintId = nanoprintId,
                NanoprintName = def.Name,
                Stage = def.Stage,
                Message = $"Nanoprint {def.Name} (ID {nanoprintId}) is already unlocked."
            };
        }

        var cost = GetResearchCostForStage(def.Stage);
        unlocked.Add(nanoprintId);

        return new ClassicResearchResult
        {
            Success = true,
            NanoprintId = nanoprintId,
            NanoprintName = def.Name,
            Stage = def.Stage,
            ConsumedCost = cost,
            Message = $"Successfully researched {def.Name} (Stage {def.Stage})."
        };
    }

    /// <summary>
    /// 2013 open beta refining yield: Yield = floor(RawQuantity * (0.50 + 0.50 * (Purity / 1000))).
    /// </summary>
    public static uint CalculateRefiningYield(uint rawQuantity, uint purity)
    {
        uint clampedPurity = Math.Clamp(purity, MinQualityLevel, MaxQualityLevel);
        double factor = 0.50 + (0.50 * (clampedPurity / 1000.0));
        return (uint)Math.Floor(rawQuantity * factor);
    }

    public static RefineResult Refine(ClassicRawResource raw, double hybridProcChance = 0.001)
    {
        if (raw.Quantity == 0)
        {
            return new RefineResult { Success = false, Message = "Raw resource quantity must be greater than 0" };
        }

        uint refinedYield = CalculateRefiningYield(raw.Quantity, raw.Purity);
        uint crystiteCost = (uint)Math.Ceiling(raw.Quantity * 0.25);

        uint hybridAward = 0;
        int rolls = (int)raw.Quantity;
        var rng = new Random(HashCode.Combine(raw.Variant, raw.QualityLevel, raw.Purity, raw.Quantity));
        for (int i = 0; i < rolls; i++)
        {
            if (rng.NextDouble() < hybridProcChance)
            {
                hybridAward++;
            }
        }

        return new RefineResult
        {
            Success = true,
            RefinedQuantity = refinedYield,
            CrystiteHybridsAwarded = hybridAward,
            CrystiteCost = crystiteCost,
            Message = $"Refined {raw.Quantity} raw {raw.Variant} into {refinedYield} units (QL {raw.QualityLevel})."
        };
    }

    /// <summary>
    /// Quality level of an output, as the mean quality of what went into it. This is the heart of
    /// classic crafting: nothing about the output is fixed by a template, it is derived from the
    /// quality of the resources the player actually gathered.
    /// </summary>
    public static uint ComputeOutputQuality(IEnumerable<(uint QualityLevel, uint Quantity)> ingredients)
    {
        ulong weighted = 0;
        ulong total = 0;

        foreach (var (quality, quantity) in ingredients)
        {
            var qty = quantity == 0 ? 1u : quantity;
            weighted += (ulong)Math.Clamp(quality, MinQualityLevel, MaxQualityLevel) * qty;
            total += qty;
        }

        if (total == 0)
        {
            return 500;
        }

        return (uint)Math.Clamp(weighted / total, MinQualityLevel, MaxQualityLevel);
    }

    /// <summary>
    /// Procedural stat generation. Damage/rate/capacity scale up with quality; mass, power draw and
    /// CPU cost scale down, which is what made a high quality level worth chasing in open beta.
    /// </summary>
    public static CraftedItemStats GenerateStats(uint qualityLevel)
    {
        double qlRatio = Math.Clamp(qualityLevel, MinQualityLevel, MaxQualityLevel) / 1000.0;

        return new CraftedItemStats
        {
            BaseDamage = Math.Round(150.0 + (350.0 * qlRatio), 1),
            SplashRadius = Math.Round(4.0 + (3.0 * qlRatio), 1),
            FireRate = Math.Round(1.0 + (0.8 * qlRatio), 2),
            ClipSize = (uint)(10 + Math.Floor(10 * qlRatio)),
            Mass = Math.Round(250.0 - (100.0 * qlRatio), 1),
            PowerDrain = Math.Round(500.0 - (150.0 * qlRatio), 1),
            CpuCost = Math.Round(100.0 - (40.0 * qlRatio), 1)
        };
    }

    /// <summary>
    /// Maximum durability of a crafted item. Open beta items were finite: a higher quality level
    /// bought a longer service life, but never an unlimited one.
    /// </summary>
    public static uint DurabilityForQuality(uint qualityLevel)
    {
        double qlRatio = Math.Clamp(qualityLevel, MinQualityLevel, MaxQualityLevel) / 1000.0;
        return (uint)Math.Round(500.0 + (1000.0 * qlRatio));
    }

    /// <summary>
    /// Total durability the item's finite repair pool can ever restore - five times its maximum
    /// durability, after which the item is permanently broken.
    /// </summary>
    public static uint RepairPoolForQuality(uint qualityLevel) => DurabilityForQuality(qualityLevel) * 5;

    /// <summary>
    /// Crafting time. Higher quality work takes longer, up to twice the base duration at QL 1000.
    /// </summary>
    public static uint CraftDurationSeconds(uint baseDurationSeconds, uint qualityLevel)
    {
        if (baseDurationSeconds == 0)
        {
            baseDurationSeconds = 60;
        }

        double qlRatio = Math.Clamp(qualityLevel, MinQualityLevel, MaxQualityLevel) / 1000.0;
        return (uint)Math.Round(baseDurationSeconds * (1.0 + qlRatio));
    }

    /// <summary>
    /// A resource's displayed quality is its PRIMARY attribute - the one matching its variant's
    /// fitting constraint. Ceramic Insulators are a Cores variant, so their Cores value is their
    /// quality; Hi-Tensile Metals are a Mass variant, so their Mass value is.
    /// </summary>
    public static uint QualityFromAttributes(ResourceVariant variant, ClassicResourceAttributes attributes)
    {
        if (attributes == null)
        {
            return 0;
        }

        var metadata = GetVariantMetadata(variant);
        return Math.Clamp(attributes.Get(metadata.PrimaryConstraint), 0u, MaxQualityLevel);
    }

    /// <summary>
    /// The secondary attribute of a resource reads at two thirds of its quality, the tertiary at one
    /// third - the "Q^" figures the original UI showed beside a resource.
    /// </summary>
    public static uint SecondaryAttributeValue(uint quality) => (uint)Math.Round(quality * 2.0 / 3.0);

    public static uint TertiaryAttributeValue(uint quality) => (uint)Math.Round(quality / 3.0);

    /// <summary>
    /// Fills in a resource's full attribute profile from its quality: the primary attribute takes
    /// the quality, the other two take the 2/3 and 1/3 readings.
    /// </summary>
    public static ClassicResourceAttributes AttributesFromQuality(ResourceVariant variant, uint quality, uint purity)
    {
        var metadata = GetVariantMetadata(variant);
        var attributes = new ClassicResourceAttributes { Purity = Math.Clamp(purity, 0u, MaxQualityLevel) };

        var secondary = SecondaryAttributeValue(quality);
        var tertiary = TertiaryAttributeValue(quality);

        var assignedSecondary = false;
        foreach (var constraint in new[] { FittingConstraint.Cores, FittingConstraint.Power, FittingConstraint.Mass })
        {
            if (constraint == metadata.PrimaryConstraint)
            {
                attributes.Set(constraint, Math.Clamp(quality, 0u, MaxQualityLevel));
                continue;
            }

            attributes.Set(constraint, assignedSecondary ? tertiary : secondary);
            assignedSecondary = true;
        }

        return attributes;
    }

    /// <summary>
    /// Quality ceiling of a nanoprint stage. Resources better than the ceiling are used as if they
    /// were exactly at it, so a Q400 resource in a Stage II recipe counts as Q250.
    /// </summary>
    public static uint StageQualityCap(uint stage)
    {
        return stage switch
        {
            1 => 125u,
            2 => 250u,
            3 => 500u,
            _ => MaxQualityLevel
        };
    }

    public static uint ApplyStageCap(uint quality, uint stage) => Math.Min(quality, StageQualityCap(stage));

    /// <summary>
    /// Checks a crafted item against a battleframe's Power / Mass / Cores budgets, including the
    /// 0.8 Equipment Resource Pool: Mass and Power share a single allowance worth 75% of their
    /// combined capacity, so a frame cannot be maxed on both at once.
    /// </summary>
    public static FittingCheckResult CheckFitting(CraftedItemStats stats, double powerBudget, double massBudget, double coreBudget)
    {
        var erpCapacity = (powerBudget + massBudget) * 0.75;
        var erpUsed = stats.PowerDrain + stats.Mass;
        var withinErp = erpUsed <= erpCapacity;

        var fits = stats.PowerDrain <= powerBudget && stats.Mass <= massBudget && stats.CpuCost <= coreBudget && withinErp;

        var reasons = new List<string>();
        if (stats.PowerDrain > powerBudget)
        {
            reasons.Add($"power {stats.PowerDrain:F0}/{powerBudget:F0}");
        }

        if (stats.Mass > massBudget)
        {
            reasons.Add($"mass {stats.Mass:F0}/{massBudget:F0}");
        }

        if (stats.CpuCost > coreBudget)
        {
            reasons.Add($"cores {stats.CpuCost:F0}/{coreBudget:F0}");
        }

        if (!withinErp)
        {
            reasons.Add($"equipment resource pool {erpUsed:F0}/{erpCapacity:F0}");
        }

        return new FittingCheckResult
        {
            Fits = fits,
            PowerUsed = stats.PowerDrain,
            MassUsed = stats.Mass,
            CoresUsed = stats.CpuCost,
            EquipmentResourcePoolUsed = erpUsed,
            EquipmentResourcePoolCapacity = erpCapacity,
            WithinEquipmentResourcePool = withinErp,
            Message = fits ? "Fits within frame budgets." : "Does not fit: " + string.Join(", ", reasons)
        };
    }

    /// <summary>
    /// Builds a crafted item instance from an explicit quality level. Used by the in-game
    /// fabrication path, which derives the quality from the resources the player consumed.
    /// </summary>
    public static CraftedItemInstance CraftItemFromQuality(uint templateSdbId, string itemName, ulong characterId, uint qualityLevel, List<ClassicSubComponent>? ingredients = null)
    {
        var quality = Math.Clamp(qualityLevel, MinQualityLevel, MaxQualityLevel);
        var maxDurability = DurabilityForQuality(quality);

        var instance = new CraftedItemInstance
        {
            TemplateSdbId = templateSdbId,
            ItemName = itemName,
            CraftedByCharacterId = characterId,
            CraftTimestampUtc = DateTime.UtcNow,
            QualityLevel = quality,
            MaxDurability = maxDurability,
            CurrentDurability = maxDurability,
            RepairPoolRemaining = RepairPoolForQuality(quality),
            CalculatedStats = GenerateStats(quality),
            SubComponents = ingredients ?? []
        };

        ItemStore[instance.ItemGuid] = instance;
        return instance;
    }

    /// <summary>
    /// Assembles a finished procedural item from a Nanoprint and its sub-components.
    /// </summary>
    public static CraftedItemInstance CraftItem(uint nanoprintId, ulong characterId, List<ClassicSubComponent> ingredients)
    {
        if (!NanoprintCatalog.TryGetValue(nanoprintId, out var nanoprint))
        {
            throw new ArgumentException($"Nanoprint ID {nanoprintId} does not exist");
        }

        if (!IsNanoprintUnlocked(characterId, nanoprintId))
        {
            throw new InvalidOperationException($"Nanoprint ID {nanoprintId} ({nanoprint.Name}, Stage {nanoprint.Stage}) is locked. Research is required before crafting.");
        }

        uint avgQl = ingredients.Count > 0 ? (uint)ingredients.Average(i => i.QualityLevel) : 500u;

        var instance = CraftItemFromQuality(nanoprint.OutputItemSdbId, $"{nanoprint.Name} (QL {avgQl})", characterId, avgQl, ingredients);

        // The historical nanoprint path kept the flat 1000/5000 durability figures.
        instance.MaxDurability = 1000;
        instance.CurrentDurability = 1000;
        instance.RepairPoolRemaining = 5000;

        return instance;
    }

    /// <summary>
    /// Applies wear. Open beta degraded items on use and on death, permanently lowering what the
    /// repair pool could give back.
    /// </summary>
    public static uint ApplyWear(CraftedItemInstance item, uint amount)
    {
        var applied = Math.Min(amount, item.CurrentDurability);
        item.CurrentDurability -= applied;
        return applied;
    }

    public static RepairResult RepairItem(Guid itemGuid, uint requestedDurability)
    {
        if (!ItemStore.TryGetValue(itemGuid, out var item))
        {
            return new RepairResult { Success = false, Message = "Item not found in store" };
        }

        return RepairItem(item, requestedDurability);
    }

    public static RepairResult RepairItem(CraftedItemInstance item, uint requestedDurability)
    {
        if (item.RepairPoolRemaining == 0)
        {
            return new RepairResult
            {
                Success = false,
                CurrentDurability = item.CurrentDurability,
                RemainingRepairPool = 0,
                IsPermanentlyBroken = true,
                Message = "Item repair pool is completely exhausted; item can no longer be repaired."
            };
        }

        uint missingDurability = item.MaxDurability - item.CurrentDurability;
        uint repairAmount = Math.Min(requestedDurability, missingDurability);
        repairAmount = Math.Min(repairAmount, item.RepairPoolRemaining);

        item.CurrentDurability += repairAmount;
        item.RepairPoolRemaining -= repairAmount;
        uint crystiteCost = repairAmount * 2;

        return new RepairResult
        {
            Success = true,
            RestoredDurability = repairAmount,
            CurrentDurability = item.CurrentDurability,
            RemainingRepairPool = item.RepairPoolRemaining,
            CrystiteCost = crystiteCost,
            IsPermanentlyBroken = item.RepairPoolRemaining == 0 && item.CurrentDurability == 0,
            Message = $"Repaired {repairAmount} durability points. {item.RepairPoolRemaining} pool remaining."
        };
    }

    public static CraftedItemInstance? GetItem(Guid guid) => ItemStore.TryGetValue(guid, out var item) ? item : null;

    /// <summary>Every crafted instance the engine holds for a character.</summary>
    public static IReadOnlyList<CraftedItemInstance> GetItemsForCharacter(ulong characterId)
    {
        return ItemStore.Values.Where(i => i.CraftedByCharacterId == characterId).ToList();
    }

    public static void RegisterItem(CraftedItemInstance item) => ItemStore[item.ItemGuid] = item;
}

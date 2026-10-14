#nullable enable
using System;
using System.Collections.Generic;
using Shared.Common.ClassicCrafting;

namespace WebHost.InGameApi.Services;

/// <summary>
/// PIN RECONSTRUCTION FIX (BUG-0078): this used to be a second, independent implementation of the
/// 2013 open beta crafting rules that only the REST API could reach, while the game client's own
/// fabrication messages were served by an unrelated prod-1962 path in GameServer. The rules now live
/// once, in <see cref="ClassicCraftingEngine"/> (Lib/Shared.Common), which both this API and the
/// in-game fabrication service call. This type is kept as a thin facade so existing callers and
/// tests keep working unchanged.
/// </summary>
public class ClassicCraftingService
{
    public static IReadOnlyDictionary<ResourceVariant, VariantMetadata> GetAllVariants() => ClassicCraftingEngine.GetAllVariants();

    public static IReadOnlyDictionary<uint, NanoprintDefinition> GetAllNanoprints() => ClassicCraftingEngine.GetAllNanoprints();

    public static VariantMetadata GetVariantMetadata(ResourceVariant variant) => ClassicCraftingEngine.GetVariantMetadata(variant);

    public static ClassicResearchCost GetResearchCostForStage(uint stage) => ClassicCraftingEngine.GetResearchCostForStage(stage);

    public static HashSet<uint> GetUnlockedNanoprints(ulong characterId) => ClassicCraftingEngine.GetUnlockedNanoprints(characterId);

    public static bool IsNanoprintUnlocked(ulong characterId, uint nanoprintId) => ClassicCraftingEngine.IsNanoprintUnlocked(characterId, nanoprintId);

    public static ClassicResearchResult ResearchNanoprint(ulong characterId, uint nanoprintId) => ClassicCraftingEngine.ResearchNanoprint(characterId, nanoprintId);

    public static uint CalculateRefiningYield(uint rawQuantity, uint purity) => ClassicCraftingEngine.CalculateRefiningYield(rawQuantity, purity);

    public static RefineResult Refine(ClassicRawResource raw, double hybridProcChance = 0.001) => ClassicCraftingEngine.Refine(raw, hybridProcChance);

    public static CraftedItemInstance CraftItem(uint nanoprintId, ulong characterId, List<ClassicSubComponent> ingredients) => ClassicCraftingEngine.CraftItem(nanoprintId, characterId, ingredients);

    public static RepairResult RepairItem(Guid itemGuid, uint requestedDurability) => ClassicCraftingEngine.RepairItem(itemGuid, requestedDurability);

    public static CraftedItemInstance? GetItem(Guid guid) => ClassicCraftingEngine.GetItem(guid);
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Data;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbfabrication;
using Shared.Common.ClassicCrafting;

namespace GameServer.Systems.Fabrication;

/// <summary>
/// PIN RECONSTRUCTION FIX (BUG-0078): runs the 2013 open beta (0.7/0.8) crafting rules on the
/// fabrication path the game client actually talks to.
///
/// The client drives crafting with the 1.7 recipe ids it already knows, so the recipe stays the
/// entry point; everything that happens after it is classic. The ingredients a player consumes
/// decide the output's quality level, the quality level decides the item's stats, its durability
/// and its finite repair pool, and it also decides how long the job takes. That is the loop open
/// beta was built around, and none of it existed on this path before - crafting consumed nothing,
/// produced nothing, and finished on a fixed timer.
/// </summary>
public static class ClassicFabrication
{
    public const uint CrystiteResourceId = 10;

    /// <summary>Fallback ingredient when a recipe declares no ingredient group of its own.</summary>
    public const uint DefaultIngredientResourceId = 30404; // Sifted Earth

    /// <summary>What a craft costs in raw resources when the recipe does not say.</summary>
    public const uint DefaultIngredientQuantity = 10;

    public sealed class CraftPlan
    {
        public uint RecipeId { get; init; }

        public uint OutputItemSdbId { get; init; }

        public uint QualityLevel { get; init; }

        public uint DurationSeconds { get; init; }

        public uint CrystiteCost { get; init; }

        public IReadOnlyList<(uint ResourceId, uint Quantity, uint Quality)> Ingredients { get; init; } = [];

        public bool Valid { get; init; }

        public string Message { get; init; } = string.Empty;
    }

    /// <summary>
    /// Works out what a craft would consume and produce, without changing anything.
    /// </summary>
    public static CraftPlan PlanCraft(CharacterInventory? inventory, Recipe? recipe, uint recipeId)
    {
        if (recipe == null)
        {
            return new CraftPlan { RecipeId = recipeId, Valid = false, Message = $"Unknown recipe {recipeId}" };
        }

        var required = ResolveIngredients(recipe);

        var ingredients = new List<(uint ResourceId, uint Quantity, uint Quality)>();
        foreach (var (resourceId, quantity) in required)
        {
            var available = inventory?.GetResourceQuantity(resourceId) ?? 0;
            if (available < quantity)
            {
                return new CraftPlan
                {
                    RecipeId = recipeId,
                    OutputItemSdbId = recipe.ItemType,
                    Valid = false,
                    Message = $"Not enough resource {resourceId}: need {quantity}, have {available}"
                };
            }

            var quality = inventory?.GetResourceQuality(resourceId) ?? 0;
            if (quality == 0)
            {
                // Resources gathered before quality tracking, or seeded starter stacks, count as the
                // mid-point of the classic scale rather than blocking the craft outright.
                quality = 500;
            }

            ingredients.Add((resourceId, quantity, quality));
        }

        var qualityLevel = ClassicCraftingEngine.ComputeOutputQuality(ingredients.Select(i => (i.Quality, i.Quantity)));

        var baseDuration = recipe.BaseBuildTime > 0 ? (uint)recipe.BaseBuildTime : 60u;
        var duration = ClassicCraftingEngine.CraftDurationSeconds(baseDuration, qualityLevel);

        var crystite = recipe.BuildCost;
        var crystiteAvailable = inventory?.GetResourceQuantity(CrystiteResourceId) ?? 0;
        if (crystite > 0 && crystiteAvailable < crystite)
        {
            return new CraftPlan
            {
                RecipeId = recipeId,
                OutputItemSdbId = recipe.ItemType,
                QualityLevel = qualityLevel,
                Valid = false,
                Message = $"Not enough crystite: need {crystite}, have {crystiteAvailable}"
            };
        }

        return new CraftPlan
        {
            RecipeId = recipeId,
            OutputItemSdbId = recipe.ItemType,
            QualityLevel = qualityLevel,
            DurationSeconds = duration,
            CrystiteCost = crystite,
            Ingredients = ingredients,
            Valid = true,
            Message = $"QL {qualityLevel}, {duration}s"
        };
    }

    /// <summary>
    /// Consumes a plan's ingredients and crystite. Returns false without consuming anything if the
    /// player no longer has them.
    /// </summary>
    public static bool ConsumePlan(CharacterInventory? inventory, CraftPlan plan)
    {
        if (inventory == null || !plan.Valid)
        {
            return false;
        }

        foreach (var (resourceId, quantity, _) in plan.Ingredients)
        {
            if (inventory.GetResourceQuantity(resourceId) < quantity)
            {
                return false;
            }
        }

        if (plan.CrystiteCost > 0 && inventory.GetResourceQuantity(CrystiteResourceId) < plan.CrystiteCost)
        {
            return false;
        }

        foreach (var (resourceId, quantity, _) in plan.Ingredients)
        {
            inventory.ConsumeResource(resourceId, quantity);
        }

        if (plan.CrystiteCost > 0)
        {
            inventory.ConsumeResource(CrystiteResourceId, plan.CrystiteCost);
        }

        return true;
    }

    /// <summary>
    /// Produces the finished item: a classic instance carrying the quality-derived stats, durability
    /// and repair pool, plus the inventory item the client will see.
    /// </summary>
    public static CraftedItemInstance? CompleteCraft(CharacterInventory? inventory, ulong characterId, uint outputItemSdbId, uint qualityLevel, uint recipeId, string? itemName = null)
    {
        if (outputItemSdbId == 0)
        {
            return null;
        }

        var instance = ClassicCraftingEngine.CraftItemFromQuality(
            outputItemSdbId,
            string.IsNullOrWhiteSpace(itemName) ? $"Recipe {recipeId} (QL {qualityLevel})" : itemName, // QA 2026-10-08: show the item, not the recipe id
            characterId,
            qualityLevel);

        if (inventory != null)
        {
            var guid = inventory.CreateItemWithDurability(outputItemSdbId, instance.MaxDurability);
            instance.ItemGuid = GuidFromItemGuid(guid);
            ClassicCraftingEngine.RegisterItem(instance);
        }

        return instance;
    }

    /// <summary>
    /// Resolves the resources a recipe consumes. Recipes that declare an ingredient group use it;
    /// everything else falls back to a flat raw-mineral cost scaled by the recipe's build cost, so
    /// that no craft is ever free.
    /// </summary>
    public static List<(uint ResourceId, uint Quantity)> ResolveIngredients(Recipe recipe)
    {
        var result = new List<(uint ResourceId, uint Quantity)>();

        var group = SDBInterface.GetIngredientsByGroup(recipe.Id);
        if (group != null && group.Count > 0)
        {
            foreach (var ingredient in group)
            {
                if (ingredient.ItemId != 0)
                {
                    result.Add((ingredient.ItemId, Math.Max(1u, recipe.BaseQuantity)));
                }
            }
        }

        if (result.Count == 0)
        {
            var quantity = recipe.BuildCost > 0
                ? Math.Clamp(recipe.BuildCost / 10u, 1u, 250u)
                : DefaultIngredientQuantity;
            result.Add((DefaultIngredientResourceId, quantity));
        }

        return result;
    }

    /// <summary>
    /// A craft planned/consumed against a <see cref="NanoprintDefinition"/> instead of a 1.7
    /// <see cref="Recipe"/>. PIN RECONSTRUCTION: the nanoprinter panel (MPU addon) drives the
    /// classic 0.8 nanoprint catalogue, not the 1.7 recipe table this class was first built
    /// around - the ingredient list, duration and crystite cost all come from the
    /// <see cref="NanoprintDefinition"/> itself, and completion still goes through
    /// <see cref="CompleteCraft"/> below so a nanoprint-sourced item is created exactly the same
    /// way as a recipe-sourced one.
    /// </summary>
    public sealed class NanoprintCraftPlan
    {
        public uint NanoprintId { get; init; }

        public uint OutputItemSdbId { get; init; }

        public uint QualityLevel { get; init; }

        public uint DurationSeconds { get; init; }

        public uint CrystiteCost { get; init; }

        public IReadOnlyList<(uint ResourceId, uint Quantity)> Ingredients { get; init; } = [];

        public bool Valid { get; init; }

        public string Message { get; init; } = string.Empty;
    }

    /// <summary>
    /// Works out what building a nanoprint would consume and produce, without changing anything.
    /// An optional ingredient the player does not hold enough of is skipped rather than blocking
    /// the craft, matching <see cref="NanoprintIngredient.IsRequired"/>.
    /// </summary>
    public static NanoprintCraftPlan PlanNanoprintCraft(CharacterInventory? inventory, NanoprintDefinition? print)
    {
        if (print == null)
        {
            return new NanoprintCraftPlan { Valid = false, Message = "Unknown nanoprint." };
        }

        var ingredients = new List<(uint ResourceId, uint Quantity)>();
        var qualitySamples = new List<(uint Quality, uint Quantity)>();

        foreach (var ingredient in print.Ingredients)
        {
            var available = inventory?.GetResourceQuantity(ingredient.SdbId) ?? 0;
            if (available < ingredient.Quantity)
            {
                if (ingredient.IsRequired)
                {
                    return new NanoprintCraftPlan
                    {
                        NanoprintId = print.NanoprintId,
                        OutputItemSdbId = print.OutputItemSdbId,
                        Valid = false,
                        Message = $"Not enough {ingredient.Name}: need {ingredient.Quantity}, have {available}"
                    };
                }

                continue;
            }

            ingredients.Add((ingredient.SdbId, ingredient.Quantity));

            var quality = inventory?.GetResourceQuality(ingredient.SdbId) ?? 0;
            qualitySamples.Add((quality == 0 ? 500u : quality, ingredient.Quantity));
        }

        if (print.BaseCrystiteCost > 0)
        {
            var haveCrystite = inventory?.GetResourceQuantity(CrystiteResourceId) ?? 0;
            if (haveCrystite < print.BaseCrystiteCost)
            {
                return new NanoprintCraftPlan
                {
                    NanoprintId = print.NanoprintId,
                    OutputItemSdbId = print.OutputItemSdbId,
                    Valid = false,
                    Message = $"Not enough crystite: need {print.BaseCrystiteCost}, have {haveCrystite}"
                };
            }
        }

        var qualityLevel = qualitySamples.Count > 0
            ? ClassicCraftingEngine.ComputeOutputQuality(qualitySamples)
            : 500u;
        qualityLevel = ClassicCraftingEngine.ApplyStageCap(qualityLevel, print.Stage);

        var duration = print.BaseCraftDurationSeconds > 0 ? print.BaseCraftDurationSeconds : 60u;

        return new NanoprintCraftPlan
        {
            NanoprintId = print.NanoprintId,
            OutputItemSdbId = print.OutputItemSdbId,
            QualityLevel = qualityLevel,
            DurationSeconds = duration,
            CrystiteCost = print.BaseCrystiteCost,
            Ingredients = ingredients,
            Valid = true,
            Message = $"QL {qualityLevel}, {duration}s"
        };
    }

    /// <summary>Consumes a nanoprint plan's ingredients and crystite. Mirrors <see cref="ConsumePlan"/>.</summary>
    public static bool ConsumeNanoprintPlan(CharacterInventory? inventory, NanoprintCraftPlan plan)
    {
        if (inventory == null || !plan.Valid)
        {
            return false;
        }

        foreach (var (resourceId, quantity) in plan.Ingredients)
        {
            if (inventory.GetResourceQuantity(resourceId) < quantity)
            {
                return false;
            }
        }

        if (plan.CrystiteCost > 0 && inventory.GetResourceQuantity(CrystiteResourceId) < plan.CrystiteCost)
        {
            return false;
        }

        foreach (var (resourceId, quantity) in plan.Ingredients)
        {
            inventory.ConsumeResource(resourceId, quantity);
        }

        if (plan.CrystiteCost > 0)
        {
            inventory.ConsumeResource(CrystiteResourceId, plan.CrystiteCost);
        }

        return true;
    }

    /// <summary>
    /// PIN RECONSTRUCTION (BUG-0078): classic 0.7/0.8 death penalty. Dying wore gear down; a crafted
    /// item could be repaired only as long as its finite pool lasted, after which it was gone for
    /// good. Applies to every crafted item this character owns that the engine still knows about.
    /// </summary>
    public static int ApplyDeathWear(ulong characterId, uint wearPerItem = 25)
    {
        var worn = 0;

        foreach (var instance in ClassicCraftingEngine.GetItemsForCharacter(characterId))
        {
            if (instance.CurrentDurability == 0)
            {
                continue;
            }

            ClassicCraftingEngine.ApplyWear(instance, wearPerItem);
            worn++;
        }

        return worn;
    }

    private static Guid GuidFromItemGuid(ulong itemGuid)
    {
        Span<byte> bytes = stackalloc byte[16];
        BitConverter.TryWriteBytes(bytes, itemGuid);
        BitConverter.TryWriteBytes(bytes[8..], itemGuid);
        return new Guid(bytes);
    }
}

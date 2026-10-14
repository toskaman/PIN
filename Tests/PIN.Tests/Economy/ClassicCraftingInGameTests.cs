using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.dbfabrication;
using GameServer.Systems.Fabrication;
using PIN.Tests.TestHelpers;
using Shared.Common.ClassicCrafting;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>
/// BUG-0078: the 0.7/0.8 open beta crafting rules running on the fabrication path the game client
/// actually uses, rather than only inside the REST API the client never calls.
/// </summary>
public class ClassicCraftingInGameTests
{
    private const uint CrystiteResourceId = 10;
    private const uint SiftedEarth = 30404;

    [Fact]
    public void OutputQuality_IsTheQuantityWeightedAverageOfTheIngredients()
    {
        // 90 units at QL 200 with 10 units at QL 1000 -> (90*200 + 10*1000) / 100 = 280
        var quality = ClassicCraftingEngine.ComputeOutputQuality([(200u, 90u), (1000u, 10u)]);
        Assert.Equal(280u, quality);

        // No ingredients at all falls back to the middle of the classic scale.
        Assert.Equal(500u, ClassicCraftingEngine.ComputeOutputQuality([]));
    }

    [Fact]
    public void HigherQuality_ImprovesOffenceAndReducesFittingCost()
    {
        var poor = ClassicCraftingEngine.GenerateStats(100);
        var excellent = ClassicCraftingEngine.GenerateStats(1000);

        Assert.True(excellent.BaseDamage > poor.BaseDamage);
        Assert.True(excellent.FireRate > poor.FireRate);
        Assert.True(excellent.ClipSize > poor.ClipSize);

        // The classic trade: better resources also make the item cheaper to fit.
        Assert.True(excellent.Mass < poor.Mass);
        Assert.True(excellent.PowerDrain < poor.PowerDrain);
        Assert.True(excellent.CpuCost < poor.CpuCost);
    }

    [Fact]
    public void Durability_ScalesWithQuality_AndTheRepairPoolIsFinite()
    {
        var poor = ClassicCraftingEngine.DurabilityForQuality(1);
        var excellent = ClassicCraftingEngine.DurabilityForQuality(1000);

        Assert.True(excellent > poor);
        Assert.Equal(ClassicCraftingEngine.DurabilityForQuality(1000) * 5, ClassicCraftingEngine.RepairPoolForQuality(1000));
    }

    [Fact]
    public void CraftDuration_GrowsWithQuality()
    {
        var quick = ClassicCraftingEngine.CraftDurationSeconds(600, 1);
        var slow = ClassicCraftingEngine.CraftDurationSeconds(600, 1000);

        Assert.True(slow > quick);
        Assert.Equal(1200u, slow); // base * (1 + 1.0) at QL 1000
    }

    [Fact]
    public void FittingCheck_RejectsAnItemThatBlowsTheFrameBudget()
    {
        var stats = ClassicCraftingEngine.GenerateStats(100);

        var fits = ClassicCraftingEngine.CheckFitting(stats, powerBudget: 1000, massBudget: 1000, coreBudget: 1000);
        Assert.True(fits.Fits);

        var doesNotFit = ClassicCraftingEngine.CheckFitting(stats, powerBudget: 10, massBudget: 1000, coreBudget: 1000);
        Assert.False(doesNotFit.Fits);
        Assert.Contains("power", doesNotFit.Message);
    }

    [Fact]
    public void Repair_DrawsFromTheFinitePool_AndEventuallyRunsOut()
    {
        var item = ClassicCraftingEngine.CraftItemFromQuality(1234, "Test", 1, 500);
        item.RepairPoolRemaining = 50;
        ClassicCraftingEngine.ApplyWear(item, 200);

        var first = ClassicCraftingEngine.RepairItem(item, 200);
        Assert.True(first.Success);
        Assert.Equal(50u, first.RestoredDurability); // capped by the remaining pool
        Assert.Equal(0u, first.RemainingRepairPool);

        var second = ClassicCraftingEngine.RepairItem(item, 10);
        Assert.False(second.Success);
        Assert.True(second.IsPermanentlyBroken);
    }

    [Fact]
    public void ResourceStacks_CarryAQuantityWeightedQualityLevel()
    {
        var inventory = BuildInventory(out _);

        inventory.AddResource(SiftedEarth, 90, 200);
        inventory.AddResource(SiftedEarth, 10, 1000);

        Assert.Equal(100u, inventory.GetResourceQuantity(SiftedEarth));
        Assert.Equal(280u, inventory.GetResourceQuality(SiftedEarth));
    }

    [Fact]
    public void PlanCraft_DerivesQualityAndDurationFromWhatThePlayerHolds()
    {
        var inventory = BuildInventory(out _);
        inventory.AddResource(SiftedEarth, 500, 800);
        inventory.AddResource(CrystiteResourceId, 5000);

        var recipe = new Recipe { Id = 4242, ItemType = 77777, BaseBuildTime = 600, BuildCost = 100, BaseQuantity = 1 };

        var plan = ClassicFabrication.PlanCraft(inventory, recipe, recipe.Id);

        Assert.True(plan.Valid, plan.Message);
        Assert.Equal(800u, plan.QualityLevel);
        Assert.Equal(ClassicCraftingEngine.CraftDurationSeconds(600, 800), plan.DurationSeconds);
        Assert.Equal(100u, plan.CrystiteCost);
        Assert.NotEmpty(plan.Ingredients);
    }

    [Fact]
    public void PlanCraft_RefusesWhenTheResourcesAreNotThere()
    {
        var inventory = BuildInventory(out _);
        var recipe = new Recipe { Id = 4243, ItemType = 77778, BaseBuildTime = 600, BuildCost = 100, BaseQuantity = 1 };

        var plan = ClassicFabrication.PlanCraft(inventory, recipe, recipe.Id);

        Assert.False(plan.Valid);
        Assert.Contains("Not enough", plan.Message);
    }

    [Fact]
    public void ConsumePlan_TakesTheIngredientsAndTheCrystite()
    {
        var inventory = BuildInventory(out _);
        inventory.AddResource(SiftedEarth, 500, 800);
        inventory.AddResource(CrystiteResourceId, 5000);

        var recipe = new Recipe { Id = 4244, ItemType = 77779, BaseBuildTime = 600, BuildCost = 100, BaseQuantity = 1 };
        var plan = ClassicFabrication.PlanCraft(inventory, recipe, recipe.Id);
        Assert.True(plan.Valid, plan.Message);

        var earthBefore = inventory.GetResourceQuantity(SiftedEarth);
        var consumed = ClassicFabrication.ConsumePlan(inventory, plan);

        Assert.True(consumed);
        Assert.True(inventory.GetResourceQuantity(SiftedEarth) < earthBefore);
        Assert.Equal(4900u, inventory.GetResourceQuantity(CrystiteResourceId));
    }

    [Fact]
    public void CompleteCraft_ProducesAQualityDerivedItemInTheInventory()
    {
        var inventory = BuildInventory(out _);

        var crafted = ClassicFabrication.CompleteCraft(inventory, characterId: 42, outputItemSdbId: 55555, qualityLevel: 900, recipeId: 4245);

        Assert.NotNull(crafted);
        Assert.Equal(900u, crafted.QualityLevel);
        Assert.Equal(ClassicCraftingEngine.DurabilityForQuality(900), crafted.MaxDurability);
        Assert.Equal(crafted.MaxDurability, crafted.CurrentDurability);
        Assert.Equal(ClassicCraftingEngine.RepairPoolForQuality(900), crafted.RepairPoolRemaining);
        Assert.True(crafted.CalculatedStats.BaseDamage > 0);

        // The item really landed in the player's inventory.
        Assert.True(inventory.HasItem(55555));
    }

    private static CharacterInventory BuildInventory(out FakeShard shard)
    {
        shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 12345, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        return inventory;
    }
}

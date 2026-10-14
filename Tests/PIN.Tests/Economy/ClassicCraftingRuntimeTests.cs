using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Shared.Common.ClassicCrafting;
using WebHost.InGameApi.Controllers;
using WebHost.InGameApi.Services;
using Xunit;

namespace PIN.Tests.Economy;

public class ClassicCraftingRuntimeTests
{
    private readonly ClassicCraftingController _controller = new();

    [Fact]
    public void Taxonomy_ContainsFiveFamiliesAndFifteenVariants()
    {
        var result = _controller.GetResourceTaxonomy("1001");
        var json = ToJson(result);

        Assert.True((bool)json["success"]!);
        Assert.Equal(5, (int)json["resource_families_count"]!);
        Assert.Equal(15, (int)json["resource_variants_count"]!);

        var variants = json["variants"]!.AsArray();
        Assert.Equal(15, variants.Count);

        var families = variants.Select(v => (string)v!["family"]!).Distinct().ToList();
        Assert.Equal(5, families.Count);
        Assert.Contains("Ceramics", families);
        Assert.Contains("Polymers", families);
        Assert.Contains("Metals", families);
        Assert.Contains("Carbons", families);
        Assert.Contains("Biomaterials", families);

        var constraints = variants.Select(v => (string)v!["primary_constraint"]!).Distinct().ToList();
        Assert.Equal(3, constraints.Count);
        Assert.Contains("Cores", constraints);
        Assert.Contains("Power", constraints);
        Assert.Contains("Mass", constraints);
    }

    [Theory]
    [InlineData(1000u, 1u, 500u)]     // 50% yield at min purity
    [InlineData(1000u, 500u, 750u)]   // 75% yield at mid purity
    [InlineData(1000u, 1000u, 1000u)] // 100% yield at max purity
    [InlineData(500u, 250u, 312u)]    // 50% + 12.5% = 62.5% -> 312
    public void RefiningYield_MatchesCanonicalPurityFormula(uint rawQty, uint purity, uint expectedYield)
    {
        uint actualYield = ClassicCraftingService.CalculateRefiningYield(rawQty, purity);
        Assert.Equal(expectedYield, actualYield);
    }

    [Fact]
    public void Refining_ProducesRefinedUnitsAndCrystiteCost()
    {
        var req = new ClassicRefineRequest
        {
            VariantId = (int)ResourceVariant.ConductiveMetals,
            QualityLevel = 750,
            Purity = 800,
            Quantity = 400
        };

        var result = _controller.RefineResource("1001", req);
        var json = ToJson(result);

        Assert.True((bool)json["success"]!);

        // Purity 800: factor = 0.50 + 0.50 * 0.8 = 0.90 -> 400 * 0.90 = 360
        Assert.Equal(360u, (uint)json["refined_quantity"]!);
        Assert.Equal(100u, (uint)json["crystite_cost"]!); // 400 * 0.25 = 100
    }

    [Fact]
    public void Nanoprints_ReturnsStagesAndSubcomponents()
    {
        var result = _controller.GetNanoprints("1001");
        var json = ToJson(result);

        Assert.True((bool)json["success"]!);
        var prints = json["nanoprints"]!.AsArray();
        Assert.NotEmpty(prints);

        var stage1 = prints.FirstOrDefault(p => (uint)p!["stage"]! == 1);
        Assert.NotNull(stage1);
        Assert.True((uint)stage1!["duration_seconds"]! > 0);
        Assert.True((uint)stage1!["crystite_cost"]! > 0);
    }

    [Fact]
    public void Crafting_CalculatesProceduralStatsFromIngredients()
    {
        var craftReq = new ClassicCraftRequest
        {
            NanoprintId = 90010, // Stage I Plasma Cannon
            Ingredients =
            [
                new ClassicCraftIngredientRequest { ComponentId = 9001, QualityLevel = 800, Bias = (int)FittingConstraint.Power },
                new ClassicCraftIngredientRequest { ComponentId = 9002, QualityLevel = 900, Bias = (int)FittingConstraint.Cores }
            ]
        };

        var result = _controller.CraftProceduralItem("1001", craftReq);
        var json = ToJson(result);

        Assert.True((bool)json["success"]!);
        Assert.Equal(850u, (uint)json["quality_level"]!); // Avg(800, 900)
        Assert.Equal(1000u, (uint)json["max_durability"]!);
        Assert.Equal(1000u, (uint)json["current_durability"]!);
        Assert.Equal(5000u, (uint)json["repair_pool"]!);

        var stats = json["stats"]!;

        // With QL 850 (qlRatio = 0.85): BaseDamage = 150 + 350*0.85 = 447.5
        Assert.Equal(447.5, (double)stats["BaseDamage"]!);
        Assert.True((double)stats["Mass"]! < 200.0); // Mass reduced by high QL
    }

    [Fact]
    public void DurabilityAndRepair_ConsumesFromFinitePoolUntilExhausted()
    {
        // 1. Craft an item
        var item = ClassicCraftingService.CraftItem(
            90010,
            1001,
            [new ClassicSubComponent { ComponentId = 9001, QualityLevel = 500, Bias = FittingConstraint.Power }]);

        Assert.Equal(1000u, item.CurrentDurability);
        Assert.Equal(5000u, item.RepairPoolRemaining);

        // 2. Simulate combat decay
        item.CurrentDurability = 700; // 300 damage

        // 3. Perform repair of 300 points
        var repairReq = new ClassicRepairRequest
        {
            ItemGuid = item.ItemGuid,
            RequestedRepairAmount = 300
        };

        var repairResult = _controller.RepairItem("1001", repairReq);
        var repairJson = ToJson(repairResult);

        Assert.True((bool)repairJson["success"]!);
        Assert.Equal(300u, (uint)repairJson["restored_durability"]!);
        Assert.Equal(1000u, (uint)repairJson["current_durability"]!);
        Assert.Equal(4700u, (uint)repairJson["remaining_repair_pool"]!);
        Assert.Equal(600u, (uint)repairJson["crystite_cost"]!); // 300 * 2 = 600

        // 4. Simulate severe wear down of repair pool
        item.RepairPoolRemaining = 100;
        item.CurrentDurability = 500;

        var exhaustReq = new ClassicRepairRequest
        {
            ItemGuid = item.ItemGuid,
            RequestedRepairAmount = 500
        };

        var exhaustResult = _controller.RepairItem("1001", exhaustReq);
        var exhaustJson = ToJson(exhaustResult);

        Assert.True((bool)exhaustJson["success"]!);
        Assert.Equal(100u, (uint)exhaustJson["restored_durability"]!); // capped by remaining 100 pool
        Assert.Equal(600u, (uint)exhaustJson["current_durability"]!);
        Assert.Equal(0u, (uint)exhaustJson["remaining_repair_pool"]!);

        // 5. Subsequent repair on exhausted pool fails
        var failResult = _controller.RepairItem("1001", exhaustReq);
        var failJson = ToJson(failResult);

        Assert.False((bool)failJson["success"]!);
        Assert.True((bool)failJson["is_permanently_broken"]!);
    }

    [Fact]
    public void Nanoprint_Research_GatingAndUnlocking()
    {
        const ulong testCharId = 8888;
        const uint stage2NanoprintId = 90020;

        // 1. Initially character only has Stage 1 unlocked; Stage 2 is locked
        var initialUnlocked = _controller.GetUnlockedResearch(testCharId.ToString());
        var initialJson = ToJson(initialUnlocked);
        Assert.True((bool)initialJson["success"]!);
        var printsArray = initialJson["unlocked_nanoprints"]!.AsArray();
        Assert.DoesNotContain(printsArray, p => (uint)p!["nanoprint_id"]! == stage2NanoprintId);

        // 2. Attempting to craft locked Stage 2 directly throws InvalidOperationException
        var lockedCraftReq = new ClassicCraftRequest
        {
            NanoprintId = stage2NanoprintId,
            Ingredients = [new ClassicCraftIngredientRequest { ComponentId = 9001, QualityLevel = 600, Bias = (int)FittingConstraint.Power }]
        };
        var lockedResult = _controller.CraftProceduralItem(testCharId.ToString(), lockedCraftReq);
        var lockedJson = ToJson(lockedResult);
        Assert.False((bool)lockedJson["success"]!);
        Assert.Contains("locked", (string)lockedJson["error"]!, StringComparison.OrdinalIgnoreCase);

        // 3. Research Stage 2 via endpoint
        var researchReq = new ClassicResearchRequest { NanoprintId = stage2NanoprintId };
        var researchResult = _controller.ResearchNanoprint(testCharId.ToString(), researchReq);
        var researchJson = ToJson(researchResult);
        Assert.True((bool)researchJson["success"]!);
        Assert.Equal(2u, (uint)researchJson["stage"]!);
        Assert.Equal(500u, (uint)researchJson["consumed_cost"]!["crystite"]!);
        Assert.Equal(250u, (uint)researchJson["consumed_cost"]!["research_points"]!);
        Assert.Equal(5u, (uint)researchJson["consumed_cost"]!["creature_dna"]!);

        // 4. Verification in unlocked catalog
        var updatedUnlocked = _controller.GetUnlockedResearch(testCharId.ToString());
        var updatedJson = ToJson(updatedUnlocked);
        var updatedArray = updatedJson["unlocked_nanoprints"]!.AsArray();
        Assert.Contains(updatedArray, p => (uint)p!["nanoprint_id"]! == stage2NanoprintId);

        // 5. Crafting Stage 2 now succeeds
        var successCraftResult = _controller.CraftProceduralItem(testCharId.ToString(), lockedCraftReq);
        var successCraftJson = ToJson(successCraftResult);
        Assert.True((bool)successCraftJson["success"]!);
        Assert.Equal("Stage II Plasma Cannon (QL 600)", (string)successCraftJson["item_name"]!);
    }

    private static JsonNode ToJson(object obj)
    {
        if (obj is ObjectResult actionResult)
        {
            return JsonSerializer.SerializeToNode(actionResult.Value)!;
        }

        return JsonSerializer.SerializeToNode(obj)!;
    }
}

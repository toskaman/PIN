#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Shared.Common.ClassicCrafting;
using WebHost.InGameApi.Services;

namespace WebHost.InGameApi.Controllers;

[ApiController]
public class ClassicCraftingController : ControllerBase
{
    [Route("api/v3/characters/{characterId}/manufacturing/classic/resources")]
    [Route("characters/{characterId}/manufacturing/classic/resources")]
    [HttpGet]
    [Produces("application/json")]
    public object GetResourceTaxonomy(string characterId)
    {
        var variants = ClassicCraftingService.GetAllVariants().Values.Select(v => new
        {
            variant_id = (int)v.Variant,
            variant_name = v.Name,
            family = v.Family.ToString(),
            primary_constraint = v.PrimaryConstraint.ToString()
        });

        return new
        {
            success = true,
            resource_families_count = 5,
            resource_variants_count = 15,
            variants = variants.ToArray()
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/classic/nanoprints")]
    [Route("characters/{characterId}/manufacturing/classic/nanoprints")]
    [HttpGet]
    [Produces("application/json")]
    public object GetNanoprints(string characterId)
    {
        var prints = ClassicCraftingService.GetAllNanoprints().Values.Select(n => new
        {
            nanoprint_id = n.NanoprintId,
            name = n.Name,
            stage = n.Stage,
            category = n.Category,
            output_sdb_id = n.OutputItemSdbId,
            duration_seconds = n.BaseCraftDurationSeconds,
            crystite_cost = n.BaseCrystiteCost,
            sub_components = n.RequiredSubComponentIds.ToArray()
        });

        return new
        {
            success = true,
            nanoprints = prints.ToArray()
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/classic/refine")]
    [Route("characters/{characterId}/manufacturing/classic/refine")]
    [HttpPost]
    [Produces("application/json")]
    public object RefineResource(string characterId, [FromBody] ClassicRefineRequest req)
    {
        var raw = new ClassicRawResource
        {
            Variant = (ResourceVariant)req.VariantId,
            QualityLevel = Math.Clamp(req.QualityLevel, 1u, 1000u),
            Purity = Math.Clamp(req.Purity, 1u, 1000u),
            Quantity = req.Quantity
        };

        var result = ClassicCraftingService.Refine(raw);
        return new
        {
            success = result.Success,
            refined_quantity = result.RefinedQuantity,
            crystite_hybrids_awarded = result.CrystiteHybridsAwarded,
            crystite_cost = result.CrystiteCost,
            message = result.Message
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/classic/craft")]
    [Route("characters/{characterId}/manufacturing/classic/craft")]
    [HttpPost]
    [Produces("application/json")]
    public object CraftProceduralItem(string characterId, [FromBody] ClassicCraftRequest req)
    {
        ulong.TryParse(characterId, out var charGuid);

        var ingredients = req.Ingredients?.Select(i => new ClassicSubComponent
        {
            ComponentId = i.ComponentId,
            Name = i.Name ?? $"Component_{i.ComponentId}",
            QualityLevel = Math.Clamp(i.QualityLevel, 1u, 1000u),
            Bias = (FittingConstraint)i.Bias
        }).ToList() ?? [];

        try
        {
            var item = ClassicCraftingService.CraftItem(req.NanoprintId, charGuid, ingredients);
            return new
            {
                success = true,
                item_guid = item.ItemGuid,
                item_name = item.ItemName,
                quality_level = item.QualityLevel,
                max_durability = item.MaxDurability,
                current_durability = item.CurrentDurability,
                repair_pool = item.RepairPoolRemaining,
                stats = item.CalculatedStats
            };
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, error = ex.Message });
        }
    }

    [Route("api/v3/characters/{characterId}/manufacturing/classic/repair")]
    [Route("characters/{characterId}/manufacturing/classic/repair")]
    [HttpPost]
    [Produces("application/json")]
    public object RepairItem(string characterId, [FromBody] ClassicRepairRequest req)
    {
        var result = ClassicCraftingService.RepairItem(req.ItemGuid, req.RequestedRepairAmount);
        return new
        {
            success = result.Success,
            restored_durability = result.RestoredDurability,
            current_durability = result.CurrentDurability,
            remaining_repair_pool = result.RemainingRepairPool,
            crystite_cost = result.CrystiteCost,
            is_permanently_broken = result.IsPermanentlyBroken,
            message = result.Message
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/classic/research/unlocked")]
    [Route("characters/{characterId}/manufacturing/classic/research/unlocked")]
    [HttpGet]
    [Produces("application/json")]
    public object GetUnlockedResearch(string characterId)
    {
        ulong.TryParse(characterId, out var charGuid);
        var unlocked = ClassicCraftingService.GetUnlockedNanoprints(charGuid);

        var details = unlocked.Select(id =>
        {
            ClassicCraftingService.GetAllNanoprints().TryGetValue(id, out var def);
            return new
            {
                nanoprint_id = id,
                name = def?.Name ?? $"Nanoprint_{id}",
                stage = def?.Stage ?? 1,
                category = def?.Category ?? "General"
            };
        });

        return new
        {
            success = true,
            unlocked_count = unlocked.Count,
            unlocked_nanoprints = details.ToArray()
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/classic/research")]
    [Route("characters/{characterId}/manufacturing/classic/research")]
    [HttpPost]
    [Produces("application/json")]
    public object ResearchNanoprint(string characterId, [FromBody] ClassicResearchRequest req)
    {
        ulong.TryParse(characterId, out var charGuid);
        var result = ClassicCraftingService.ResearchNanoprint(charGuid, req.NanoprintId);

        if (!result.Success)
        {
            return BadRequest(new
            {
                success = false,
                nanoprint_id = req.NanoprintId,
                message = result.Message
            });
        }

        return new
        {
            success = true,
            nanoprint_id = result.NanoprintId,
            name = result.NanoprintName,
            stage = result.Stage,
            consumed_cost = new
            {
                crystite = result.ConsumedCost.CrystiteCost,
                research_points = result.ConsumedCost.ResearchPointsCost,
                creature_dna = result.ConsumedCost.CreatureDnaCost,
                chosen_tech = result.ConsumedCost.ChosenTechCost
            },
            message = result.Message
        };
    }
}

public class ClassicResearchRequest
{
    public uint NanoprintId { get; set; }
}

public class ClassicRefineRequest
{
    public int VariantId { get; set; }
    public uint QualityLevel { get; set; }
    public uint Purity { get; set; }
    public uint Quantity { get; set; }
}

public class ClassicCraftIngredientRequest
{
    public uint ComponentId { get; set; }
    public string? Name { get; set; }
    public uint QualityLevel { get; set; }
    public int Bias { get; set; }
}

public class ClassicCraftRequest
{
    public uint NanoprintId { get; set; }
    public List<ClassicCraftIngredientRequest>? Ingredients { get; set; }
}

public class ClassicRepairRequest
{
    public Guid ItemGuid { get; set; }
    public uint RequestedRepairAmount { get; set; }
}

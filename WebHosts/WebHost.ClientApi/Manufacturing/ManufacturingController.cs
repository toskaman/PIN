#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;

namespace WebHost.ClientApi.Manufacturing;

[ApiController]
public class ManufacturingController : ControllerBase
{
    private static readonly ConcurrentDictionary<ulong, List<WorkbenchSlot>> Workbenches = new();
    private static readonly ConcurrentDictionary<ulong, HashSet<uint>> Certs = new();
    private readonly Characters.ICharactersRepository _charactersRepository;

    public ManufacturingController(Characters.ICharactersRepository? charactersRepository = null)
    {
        _charactersRepository = charactersRepository ?? new Characters.CharactersRepository();
    }

    [Route("api/v3/characters/{characterId}/manufacturing/workbenches")]
    [Route("characters/{characterId}/manufacturing/workbenches")]
    [HttpGet]
    [Produces("application/json")]
    public object GetWorkbenches(string characterId)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            charGuid = 1001;
        }

        var slots = Workbenches.GetOrAdd(charGuid, _ =>
        [
            new WorkbenchSlot { SlotId = 1, State = "idle" },
            new WorkbenchSlot { SlotId = 2, State = "idle" },
            new WorkbenchSlot { SlotId = 3, State = "idle" },
            new WorkbenchSlot { SlotId = 4, State = "idle" },
        ]);

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var slot in slots)
        {
            if (slot.State == "crafting" && slot.FinishesAt <= now)
            {
                slot.State = "completed";
            }
        }

        return new
        {
            character_guid = charGuid,
            max_slots = 8,
            slots = slots.ToArray()
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/certs")]
    [Route("characters/{characterId}/manufacturing/certs")]
    [HttpGet]
    [Produces("application/json")]
    public object GetCerts(string characterId)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            charGuid = 1001;
        }

        var certList = Certs.GetOrAdd(charGuid, _ => [735, 736, 737, 738, 739, 740, 741, 742, 743, 744, 745, 746, 748]);

        return new
        {
            character_guid = charGuid,
            certificates = certList.ToArray()
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/preview")]
    [Route("characters/{characterId}/manufacturing/preview")]
    [HttpPost]
    [Produces("application/json")]
    public object PreviewRecipe(string characterId, [FromBody] CraftPreviewRequest req)
    {
        uint recipeId = req.RecipeId != 0 ? req.RecipeId : 10001;
        uint duration = req.DurationSeconds != 0 ? req.DurationSeconds : 30;
        uint crystite = req.CrystiteCost != 0 ? req.CrystiteCost : 100;

        return new
        {
            recipe_id = recipeId,
            crystite_cost = crystite,
            duration_seconds = duration,
            output_item_sdb_id = req.OutputItemSdbId != 0 ? req.OutputItemSdbId : 76331u,
            output_quantity = req.OutputQuantity != 0 ? req.OutputQuantity : 1u,
            required_ingredients = req.Ingredients ??
            [
                new Ingredient { ItemSdbId = 10, Quantity = 100 }
            ]
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/craft")]
    [Route("characters/{characterId}/manufacturing/craft")]
    [HttpPost]
    [Produces("application/json")]
    public object StartCraft(string characterId, [FromBody] StartCraftRequest req)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            charGuid = 1001;
        }

        var slots = Workbenches.GetOrAdd(charGuid, _ => []);
        var idleSlot = slots.FirstOrDefault(s => s.State == "idle");
        if (idleSlot == null)
        {
            if (slots.Count < 8)
            {
                idleSlot = new WorkbenchSlot { SlotId = (uint)slots.Count + 1 };
                slots.Add(idleSlot);
            }
            else
            {
                return BadRequest(new { error = "All workbench slots are currently occupied" });
            }
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        uint dur = req.DurationSeconds;

        idleSlot.State = dur == 0 ? "completed" : "crafting";
        idleSlot.RecipeId = req.RecipeId;
        idleSlot.ItemSdbId = req.ItemSdbId;
        idleSlot.Quantity = req.Quantity != 0 ? req.Quantity : 1;
        idleSlot.StartedAt = now;
        idleSlot.FinishesAt = now + dur;

        return new
        {
            success = true,
            slot = idleSlot
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/claim")]
    [Route("characters/{characterId}/manufacturing/claim")]
    [HttpPost]
    [Produces("application/json")]
    public object ClaimItem(string characterId, [FromBody] ClaimRequest req)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            charGuid = 1001;
        }

        if (!Workbenches.TryGetValue(charGuid, out var slots))
        {
            return NotFound(new { error = "No workbenches found for character" });
        }

        var slot = slots.FirstOrDefault(s => s.SlotId == req.SlotId);
        if (slot == null)
        {
            return BadRequest(new { error = "Slot not found" });
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (slot.State == "crafting" && slot.FinishesAt <= now)
        {
            slot.State = "completed";
        }

        if (slot.State != "completed")
        {
            return BadRequest(new { error = "Slot is not ready to claim" });
        }

        var claimedItem = new
        {
            item_sdb_id = slot.ItemSdbId,
            quantity = slot.Quantity
        };

        slot.State = "idle";
        slot.RecipeId = 0;
        slot.ItemSdbId = 0;
        slot.Quantity = 0;
        slot.StartedAt = 0;
        slot.FinishesAt = 0;

        return new
        {
            success = true,
            claimed = claimedItem
        };
    }

    [Route("api/v3/characters/{characterId}/manufacturing/cancel")]
    [Route("characters/{characterId}/manufacturing/cancel")]
    [HttpPost]
    [Produces("application/json")]
    public object CancelCraft(string characterId, [FromBody] ClaimRequest req)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            charGuid = 1001;
        }

        if (!Workbenches.TryGetValue(charGuid, out var slots))
        {
            return NotFound(new { error = "No workbenches found for character" });
        }

        var slot = slots.FirstOrDefault(s => s.SlotId == req.SlotId);
        if (slot == null)
        {
            return BadRequest(new { error = "Slot not found" });
        }

        slot.State = "idle";
        slot.RecipeId = 0;
        slot.ItemSdbId = 0;
        slot.Quantity = 0;
        slot.StartedAt = 0;
        slot.FinishesAt = 0;

        return new
        {
            success = true,
            message = "Crafting job cancelled"
        };
    }

    [Route("api/v3/characters/{characterId}/crafting/salvage")]
    [Route("api/v3/characters/{characterId}/manufacturing/salvage")]
    [Route("characters/{characterId}/crafting/salvage")]
    [Route("characters/{characterId}/manufacturing/salvage")]
    [HttpPost]
    [Produces("application/json")]
    public object SalvageItem(string characterId, [FromBody] SalvageRequest? req)
    {
        // QA 2026-10-09: this route paid 150 Crystite per "item" even when nothing was consumed (any id, any quantity),
        // fell back to character 1001 and wrote characters.json under a live game server. The game client salvages
        // through the game server (GSS SalvageRequest); this offline tool route now only pays for items it removed.
        if (!ulong.TryParse(characterId, out var charGuid) || charGuid == 0 || req == null || req.ItemSdbId == 0)
        {
            return BadRequest(new { code = "ERR_INVALID_REQUEST", message = "Invalid salvage request." });
        }

        if (Services.TransactionBridgeClient.OnlineCharacters().Contains(charGuid & ~0xFFUL))
        {
            return Conflict(new { code = "ERR_SALVAGE_IN_GAME", message = "Salvage from the in-game inventory while you are online." });
        }

        var character = _charactersRepository.GetCharacter(charGuid);
        uint count = req.Quantity > 0 ? Math.Min(req.Quantity, 1000u) : 1;
        if (character == null || !_charactersRepository.ConsumeBagItem(charGuid, req.ItemSdbId, count))
        {
            return BadRequest(new { code = "ERR_NOT_ENOUGH_ITEMS", message = "Not enough items to salvage." });
        }

        uint totalCrystite = 150 * count;
        uint totalJunk = 3 * count;
        uint totalCircuit = 1 * count;

        {
            _charactersRepository.UpdateCurrencies(charGuid, character.Crystite + totalCrystite, character.RedBeans);

            // Add Junk Salvage (86704)
            var junk = character.Resources.FirstOrDefault(r => r.ItemSdbId == 86704);
            if (junk != null)
            {
                junk.Quantity += totalJunk;
            }
            else
            {
                character.Resources.Add(new WebHost.ClientApi.Characters.Models.Resources { ItemSdbId = 86704, Quantity = totalJunk });
            }

            // Add Circuit Salvage (86708)
            var circuit = character.Resources.FirstOrDefault(r => r.ItemSdbId == 86708);
            if (circuit != null)
            {
                circuit.Quantity += totalCircuit;
            }
            else
            {
                character.Resources.Add(new WebHost.ClientApi.Characters.Models.Resources { ItemSdbId = 86708, Quantity = totalCircuit });
            }
        }

        return new
        {
            success = true,
            crystite_awarded = totalCrystite,
            rewards = new object[]
            {
                new { item_sdb_id = 86704, quantity = totalJunk },
                new { item_sdb_id = 86708, quantity = totalCircuit }
            }
        };
    }
}

public class SalvageRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("item_guid")]
    public ulong ItemGuid { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("items")]
    public List<ulong>? Items { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("item_sdb_id")]
    public uint ItemSdbId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("quantity")]
    public uint Quantity { get; set; } = 1;
}

public class WorkbenchSlot
{
    public uint SlotId { get; set; }
    public string State { get; set; } = "idle";
    public uint RecipeId { get; set; }
    public uint ItemSdbId { get; set; }
    public uint Quantity { get; set; }
    public long StartedAt { get; set; }
    public long FinishesAt { get; set; }
}

public class CraftPreviewRequest
{
    public uint RecipeId { get; set; }
    public uint OutputItemSdbId { get; set; }
    public uint OutputQuantity { get; set; }
    public uint DurationSeconds { get; set; }
    public uint CrystiteCost { get; set; }
    public List<Ingredient>? Ingredients { get; set; }
}

public class StartCraftRequest
{
    public uint RecipeId { get; set; }
    public uint ItemSdbId { get; set; }
    public uint Quantity { get; set; }
    public uint DurationSeconds { get; set; }
}

public class ClaimRequest
{
    public uint SlotId { get; set; }
}

public class Ingredient
{
    public uint ItemSdbId { get; set; }
    public uint Quantity { get; set; }
}

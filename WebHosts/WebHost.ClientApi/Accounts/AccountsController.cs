#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Accounts.Models;
using WebHost.ClientApi.Characters.Models;

namespace WebHost.ClientApi.Accounts;

[ApiController]
public class AccountsController : ControllerBase
{
    private readonly Characters.ICharactersRepository _charactersRepository;

    public AccountsController(Characters.ICharactersRepository? charactersRepository = null)
    {
        _charactersRepository = charactersRepository ?? new Characters.CharactersRepository();
    }

    [Route("api/v2/accounts")]
    [HttpPost]
    public object CreateAccount([FromBody] CreateAccountPost post)
    {
        // Round 7: real account creation (email + password -> uid + signing key, see Services.Red5Signature).
        var (account, error) = Services.AccountStore.Shared.Create(post?.Email, post?.ConfirmEmail, post?.Password, post?.ConfirmPassword);
        if (account == null)
        {
            return BadRequest(new { error = true, code = error, message = error });
        }

        return new { error = false };
    }

    [Route("api/v2/accounts/login")]
    [HttpPost]
    public AccountStatus Login()
    {
        // Round 7: the signed account (strict mode refuses unsigned logins in Services.AccountFilter).
        var account = Services.AccountFilter.Current(HttpContext);
        return new AccountStatus
               {
                   AccountId = account?.AccountId ?? 0x1122334455667788,
                   CanLogin = true,
                   IsDev = account?.IsDev ?? false,
                   SteamAuthPrompt = false,
                   SkipPrecursor = false,
                   CaisStatus = new CaisStatus { Duration = 0, ExpiresAt = 0, State = "disabled" },
                   CharacterLimit = 40,
                   IsVip = true,
                   VipExpiration = 0,
                   CreatedAt = new DateTimeOffset(DateTime.Now).ToUnixTimeSeconds()
               };
    }

    [Route("api/v2/accounts/current/status")]
    [HttpGet]
    public object CurrentStatus()
    {
        // Release 2026-10-03: banned accounts never reach here (AccountFilter answers 403); report the stored flag anyway.
        var account = Services.AccountFilter.Current(HttpContext);
        bool banned = account?.Banned ?? false;
        return new CurrentStatus { IsActive = !banned, CanLogin = !banned, IsDev = false, IsBanned = banned };
    }

    [Route("api/v2/accounts/change_language")]
    [HttpPost]
    public void ChangeLanguage()
    {
        Ok();
    }

    [Route("api/v2/accounts/character_slots")]
    [HttpGet]
    public object CharacterSlots()
    {
        return Array.Empty<object>();
    }

    [Route("api/v3/characters/{characterId}/titles")]
    [HttpGet]
    public object CharacterTitles(string characterId)
    {
        if (string.IsNullOrEmpty(characterId))
        {
            return new { };
        }

        var characterTitles = new object[]
        {
            new Titles { Id = 117, Name = "Founder" },
            new Titles { Id = 128, Name = "Beta Commando" },
            new Titles { Id = 133, Name = "Beta Vanguard" },
            new Titles { Id = 135, Name = "Commander" },
            new Titles { Id = 136, Name = "Lieutenant" },
            new Titles { Id = 137, Name = "Ensign" },
            new Titles { Id = 144, Name = "Master Blaster" },
            new Titles { Id = 149, Name = "The Gun Show" },
            new Titles { Id = 150, Name = "Arc Runner" },
            new Titles { Id = 152, Name = "Pyromaniac" },
            new Titles { Id = 156, Name = "Barricade" },
            new Titles { Id = 158, Name = "Herald of Decay" },
            new Titles { Id = 171, Name = "Beta Trooper" }
        };

        return characterTitles;
    }

    [Route("api/v3/characters/{characterId}/garage_slots")]
    [HttpGet]
    [Produces("application/json")]
    public object GarageSlots(string characterId)
    {
        // BattleframeGarage.lua builds owned frames from the live GSS loadout list. It applies
        // these optional HTTP rows only when item_guid matches a live loadout. The old rows
        // contained GUIDs from one unrelated retail capture and could never match this player.
        // Until live loadout/item GUIDs are shared with ClientApi, return no supplemental rows.
        return Array.Empty<GarageSlots>();
    }

    [Route("api/v3/characters/{characterId}/garage_slots/{frameId}/perks")]
    [HttpGet]
    [Produces("application/json")]
    public object GarageSlotPerks(string characterId, string frameId)
    {
        if (string.IsNullOrEmpty(characterId) || string.IsNullOrEmpty(frameId))
        {
            return new { };
        }

        ulong.TryParse(characterId, out var charGuid);
        var perks = _charactersRepository.GetFramePerks(charGuid, frameId);

        var dir = Services.TransactionBridgeClient.ServerDataDirectory;
        // Round 8: base allowance + purchased - spent by lock-ins (TransactionService.SetPerks).
        uint respecs = dir == null
            ? Shared.Common.Economy.EconomyLedger.BasePerkRespecs
            : Shared.Common.Economy.EconomyLedger.RemainingPerkRespecs(Shared.Common.Economy.EconomyLedger.Get(charGuid, dir));
        return new
        {
            perks = perks.ToArray(),
            respecs,
            max_points = 21
        };
    }

    [Route("api/v3/characters/{characterId}/garage_slots/{frameId}/perks")]
    [HttpPost]
    [Produces("application/json")]
    public object GarageSlotPerksPost(string characterId, string frameId, [FromBody] GarageSlotPerksPostReq? req)
    {
        // Release gate 2026-09-28: the game server validates ownership, SDB perk costs and the frame-level perk
        // pool, then applies and persists the selection (TransactionBridge). The client treats any HTTP 200 as a
        // completed lock-in, so every rejection must be an HTTP error.
        if (!ulong.TryParse(characterId, out var charGuid) || !int.TryParse(frameId, out var loadoutId) || req?.Perks == null)
        {
            return BadRequest(new { code = "ERR_PERK_INVALID", message = "Malformed perk request." });
        }

        return ToHttp(Services.TransactionBridgeClient.SetPerks(charGuid, loadoutId, req.Perks.ToArray()), new { success = true, perks = req.Perks });
    }

    [Route("api/v3/characters/{characterId}/garage_slots/unlock_slot")]
    [HttpPost]
    [Produces("application/json")]
    public object UnlockSlot(string characterId, [FromBody] UnlockSlotReq? req)
    {
        // Release gate 2026-09-28: prod-1962 slots unlock by frame level only (LoadoutSlot.level_requirement; slot
        // certificates carry xp_value 0; the XP purchase UI is commented out in BattleframeGarage.lua). The game
        // server checks ownership and the frame's own level; nothing is spent.
        if (!ulong.TryParse(characterId, out var charGuid) || !uint.TryParse(req?.FrameId, out var frame) || !uint.TryParse(req?.SlotId, out var slot))
        {
            return BadRequest(new { code = "ERR_SLOT_INVALID", message = "Malformed unlock request." });
        }

        return ToHttp(Services.TransactionBridgeClient.UnlockSlot(charGuid, frame, slot), new { success = true });
    }

    [Route("api/v3/characters/{characterId}/garage_slots/purchase_battleframe")]
    [HttpPost]
    [Produces("application/json")]
    public object PurchaseBattleframe(string characterId, [FromBody] PurchaseFrameReq? req)
    {
        // Round 6: 100 Red Beans or 10 Pilot Tokens (client NORMAL_PRICES), debited and granted by the game server.
        if (!ulong.TryParse(characterId, out var charGuid) || req == null || req.SdbId == 0 || string.IsNullOrEmpty(req.CurrencyType))
        {
            return BadRequest(new { code = "ERR_FRAME_INVALID", message = "Malformed purchase request." });
        }

        return ToHttp(Services.TransactionBridgeClient.PurchaseFrame(charGuid, req.SdbId, req.CurrencyType), new { success = true, sdb_id = req.SdbId });
    }

    [Route("api/v3/characters/{characterId}/items/repair")]
    [HttpPost]
    [Produces("application/json")]
    public object RepairItems(string characterId, [FromBody] RepairItemsReq? req)
    {
        // Release gate 2026-09-28: repaired by the game server against the live inventory (owned items only,
        // Crystite debited atomically, see TransactionService.Repair). The prod-1962 garage uses the GSS
        // RepairRequest; this HTTP route serves the older Sinvironment repair shop.
        if (!ulong.TryParse(characterId, out var charGuid) || req?.ItemIds == null || req.ItemIds.Count == 0)
        {
            return BadRequest(new { code = "ERR_REPAIR_INVALID", message = "Malformed repair request." });
        }

        return ToHttp(Services.TransactionBridgeClient.Repair(charGuid, req.ItemIds.ToArray()), new { success = true });
    }

    [Route("api/v3/characters/{characterId}/trade/purchase")]
    [HttpPost]
    [Produces("application/json")]
    public object TradePurchase(string characterId, [FromBody] TradePurchaseReq? req)
    {
        // Round 6: products and prices come from Shared.Common.Economy.StoreCatalog on the game server side.
        if (!ulong.TryParse(characterId, out var charGuid) || req == null || req.ProductId == 0)
        {
            return BadRequest(new { code = "ERR_PRODUCT_INVALID", message = "Malformed purchase request." });
        }

        return ToHttp(Services.TransactionBridgeClient.TradePurchase(charGuid, req.ProductId, req.PriceId), new { success = true, product_id = req.ProductId });
    }

    private ObjectResult ToHttp(Services.TransactionBridgeReply reply, object successBody)
    {
        if (reply.Success)
        {
            return Ok(successBody);
        }

        int status = reply.Code switch
        {
            "ERR_GAME_SERVER_UNAVAILABLE" or "ERR_GAME_SERVER_TIMEOUT" => 503,
            "ERR_NOT_CONNECTED" => 409,
            "ERR_LOADOUT_NOT_OWNED" or "ERR_FRAME_NOT_OWNED" => 403,
            "ERR_FRAME_OWNED" => 409,
            _ => 400,
        };
        return StatusCode(status, new { code = reply.Code, message = reply.Message });
    }

    // Temporary location
    [Route("api/v3/ui_actions")]
    [HttpPost]
    public void UIActions()
    {
        /*
         * POST is the following (example):
         *[
         *  {
         *    "screen_reference_id":48808253,
         *    "screen":"crafting",
         *    "action":"open"
         *  }
         *]
         *
         * What is this for? Logging?
         * Return seems to always have been empty.
         */

        Ok();
    }

    [Route("api/v3/garage_slots/battleframes_for_sale")]
    [HttpGet]
    [Produces("application/json")]
    public object BattleframesForSale()
    {
        // Round 6: BattleFrameTerminal.lua reads a map frameSdbId -> {unlocked, redbean, battleframe_token}; a frame is
        // "free" only when unlocked and both prices are 0, otherwise the Red Bean prompt is shown.
        return Shared.Common.Economy.StoreCatalog.AdvancedFrames.ToDictionary(
            id => id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => (object)new
            {
                unlocked = false,
                redbean = Shared.Common.Economy.StoreCatalog.FrameRedBeanPrice,
                battleframe_token = Shared.Common.Economy.StoreCatalog.FramePilotTokenPrice,
            });
    }
}

public class GarageSlotPerksPostReq
{
    [System.Text.Json.Serialization.JsonPropertyName("perks")]
    public System.Collections.Generic.List<uint> Perks { get; set; } = [];

    [System.Text.Json.Serialization.JsonPropertyName("respec")]
    public bool Respec { get; set; }
}

public class UnlockSlotReq
{
    [System.Text.Json.Serialization.JsonPropertyName("frame_id")]
    public string? FrameId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("slot_id")]
    public string? SlotId { get; set; }
}

public class PurchaseFrameReq
{
    [System.Text.Json.Serialization.JsonPropertyName("sdb_id")]
    public uint SdbId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("currency_type")]
    public string? CurrencyType { get; set; }
}

public class RepairItemsReq
{
    [System.Text.Json.Serialization.JsonPropertyName("item_ids")]
    public System.Collections.Generic.List<ulong> ItemIds { get; set; } = [];

    [System.Text.Json.Serialization.JsonPropertyName("repair_level")]
    public int RepairLevel { get; set; }
}

public class TradePurchaseReq
{
    [System.Text.Json.Serialization.JsonPropertyName("product_id")]
    public uint ProductId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("price_id")]
    public uint PriceId { get; set; }
}

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Serilog;
using Shared.Common.Visuals;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Models.Base;

namespace WebHost.ClientApi.Characters;

[ApiController]
public class CharactersController : ControllerBase
{
    private readonly ICharactersRepository _charactersRepository;

    // Release 2026-10-03: name check and creation must be atomic (two requests could otherwise both see a free name).
    private static readonly object CreateGate = new();

    /// <summary>Release 2026-10-03: the account character limit announced by AccountsController.Login.</summary>
    public const int CharacterLimitPerAccount = 40;

    /// <summary>Starting frames offered by character creation (others fall back to the default frame).</summary>
    private static readonly HashSet<int> StartingFrames = [75772, 75773, 75774, 75775, 76164, 76331, 76332];

    /// <summary>
    /// Release 2026-10-03: server-side name rule. 3-20 characters, letters (any script), digits, '_' or '-',
    /// starting with a letter. The client-side validate_name call was advisory only.
    /// </summary>
    public static bool IsValidCharacterName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length < 3 || name.Length > 20 || !char.IsLetter(name[0]))
        {
            return false;
        }

        return name.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-');
    }

    public CharactersController(ICharactersRepository charactersRepository)
    {
        _charactersRepository = charactersRepository;
    }

    [Route("api/v2/characters/list")]
    [HttpGet]
    public CharactersList GetCharactersList()
    {
        // Only return player-created characters. Returning all 39 dev zone
        // warp characters crashes the client (heap overflow in character
        // plate creation / MultiByteToWideChar).
        var list = _charactersRepository.GetPlayerCharacters();

        // Round 7: a signed request only sees its own account's characters (unowned ones are claimed).
        var account = Services.AccountFilter.Current(HttpContext);
        if (account != null)
        {
            foreach (var c in list.Characters.Where(c => string.IsNullOrEmpty(c.AccountUid)).ToList())
            {
                if (Services.AccountStore.Shared.ClaimUnownedCharacters && _charactersRepository.SetAccount(c.CharacterGuid, account.Uid))
                {
                    c.AccountUid = account.Uid;
                }
            }

            list.Characters = list.Characters.Where(c => c.AccountUid == account.Uid).ToList();
            var dir = Services.TransactionBridgeClient.ServerDataDirectory;
            if (dir != null)
            {
                Shared.Common.Accounts.LoginGrants.Grant(dir, list.Characters.Select(c => c.CharacterGuid), account.Uid, HttpContext.Connection.RemoteIpAddress, System.DateTime.UtcNow);
            }
        }

        return list;
    }

    [Route("api/v1/characters/{characterId}/data")]
    [HttpGet]
    [Produces("application/json")]
    public object CharacterData(string characterId)
    {
        if (string.IsNullOrEmpty(characterId))
        {
            return new { };
        }

        string key = "76336_0";
        if (Request.Query.Count > 0)
        {
            key = Request.Query.Keys.FirstOrDefault(k => k != "characterId") ?? "76336_0";
        }

        var data = new CharacterData
                   {
                       Key = key,
                       Namespace = "bfAbiMap",
                       Value = "0,1,2,3"
                   };

        return data;
    }

    [Route("api/v3/characters/{characterId}/inventories/bag")]
    [HttpGet]
    [Produces("application/json")]
    public object InventoriesBag(string characterId)
    {
        if (string.IsNullOrEmpty(characterId) || !ulong.TryParse(characterId, out var guid))
        {
            return new { };
        }

        return _charactersRepository.GetBag(guid);
    }

    [Route("api/v3/characters/{characterId}/inventories/gear/items")]
    [HttpGet]
    [Produces("application/json")]
    public object InventoriesGearItems(string characterId)
    {
        if (string.IsNullOrEmpty(characterId) || !ulong.TryParse(characterId, out var guid))
        {
            return new { };
        }

        return _charactersRepository.GetGearItems(guid);
    }

    [Route("api/v1/characters/validate_name")]
    [HttpPost]
    [Produces("application/json")]
    public object ValidateCharacterName([FromBody] CharacterName characterName)
    {
        if (string.IsNullOrEmpty(characterName?.Name) || !IsValidCharacterName(characterName.Name) || !_charactersRepository.IsNameAvailable(characterName.Name))
        {
            return new { valid = false };
        }

        return new { valid = true };
    }

    [Route("api/v1/characters")]
    [HttpPost]
    [Produces("application/json")]
    public object CreateCharacter([FromBody] CharacterCreate characterCreateData)
    {
        if (characterCreateData == null || string.IsNullOrWhiteSpace(characterCreateData.Name))
        {
            return BadRequest();
        }

        // Release 2026-10-03: never trust client-supplied privileges or arbitrary frames; enforce the name rules here.
        characterCreateData.Name = characterCreateData.Name.Trim();
        characterCreateData.IsDev = false;
        if (!StartingFrames.Contains(characterCreateData.StartClassId))
        {
            characterCreateData.StartClassId = 0;
        }

        if (!IsValidCharacterName(characterCreateData.Name))
        {
            return BadRequest(new { code = "ERR_INVALID_NAME", message = "Names use 3-20 letters, digits, '_' or '-' and start with a letter." });
        }

        var owner = Services.AccountFilter.Current(HttpContext);
        Character character;
        lock (CreateGate)
        {
            if (!_charactersRepository.IsNameAvailable(characterCreateData.Name))
            {
                return Conflict(new { code = "ERR_NAME_UNAVAILABLE", message = "This character name is already taken." });
            }

            if (owner != null && _charactersRepository.GetPlayerCharacters().Characters
                    .Count(c => c.IsActive && string.Equals(c.AccountUid, owner.Uid, StringComparison.Ordinal)) >= CharacterLimitPerAccount)
            {
                return Conflict(new { code = "ERR_CHARACTER_LIMIT", message = "This account has reached its character limit." });
            }

            character = _charactersRepository.CreateCharacter(characterCreateData);
            if (owner != null)
            {
                if (!_charactersRepository.SetAccount(character.CharacterGuid, owner.Uid))
                {
                    return Conflict(new { code = "ERR_CHARACTER_CLAIM", message = "Character ownership could not be assigned." });
                }
            }
        }

        return new
        {
            character_guid = character.CharacterGuid,
            guid = character.CharacterGuid,
            id = character.CharacterGuid,
            created_at = character.CreatedAt,
            updated_at = character.CreatedAt,
            name = character.Name,
            head_accAId = characterCreateData.HeadAccessoryA,
            head_accBId = 0,
            head_mainId = characterCreateData.Head,
            is_active = true,
            is_dev = character.IsDev,
            max_frame_level = character.MaxFrameLevel,
            needs_name_change = false,
            pool_id = 0,
            race = 0,
            time_played_secs = 0,
            title_id = 0,
            unique_name = character.UniqueName,
            voice_setId = characterCreateData.VoiceSet,
            gender = characterCreateData.Gender
        };
    }

    [Route("api/v1/characters/{characterGuid}/delete")]
    [HttpPost]
    [Produces("application/json")]
    public object DeleteCharacter(ulong characterGuid)
    {
        bool success = _charactersRepository.DeleteCharacter(characterGuid);
        return new { success };
    }

    [Route("api/v1/characters/{characterGuid}/session")]
    [HttpPost]
    [Produces("application/json")]
    public object UpdateCharacterSession(ulong characterGuid, [FromBody] CharacterSessionUpdate update)
    {
        if (update == null)
        {
            return BadRequest();
        }

        bool success = _charactersRepository.SaveCharacterSession(
            characterGuid,
            update.AdditionalTimePlayedSecs,
            update.PosX,
            update.PosY,
            update.PosZ,
            update.ZoneId,
            update.Health,
            update.Experience);

        return new { success };
    }

    [Route("api/v2/characters/{characterId}/visual_loadouts")]
    [HttpGet]
    [Produces("application/json")]
    public object GetVisualLoadouts(string characterId)
    {
        ulong charGuid = 0;
        ulong.TryParse(characterId, out charGuid);
        var character = _charactersRepository.GetCharacter(charGuid);

        var visuals = character?.Visuals;
        var gender = character?.Gender ?? 0;
        var defaultHead = gender == 1 ? 10026u : 10002u;
        var headId = (visuals?.Head?.Id is > 0) ? (uint)visuals.Head.Id : defaultHead;
        var voiceSet = (uint)(visuals?.VoiceSet?.Id is > 0 ? (uint)visuals.VoiceSet.Id : (gender == 1 ? 1033u : 1001u));
        var eyeId = (uint)(visuals?.Eyes?.Id is > 0 ? (uint)visuals.Eyes.Id : 10001u);
        var skinColorId = (uint)(visuals?.SkinColor?.Id is > 0 ? (uint)visuals.SkinColor.Id : (gender == 1 ? 118970u : 77178u));
        var eyeColorId = (uint)(visuals?.EyeColor?.Id is > 0 ? (uint)visuals.EyeColor.Id : (gender == 1 ? 118980u : 77182u));
        var hairColorId = (uint)(visuals?.HairColor?.Id is > 0 ? (uint)visuals.HairColor.Id : (gender == 1 ? 77193u : 77187u));
        var facialHairColorId = (uint)(visuals?.FacialHairColor?.Id is > 0 ? (uint)visuals.FacialHairColor.Id : hairColorId);
        var warpaintColors = (visuals?.Warpaint != null && !VisualPaletteResolver.IsDummyPinkWarpaint(visuals.Warpaint, visuals.WarpaintId))
            ? visuals.Warpaint
            : VisualPaletteResolver.GetDefaultWarpaint(character?.FrameSdbId ?? 76331).Colors;

        var headAccessories = new List<object>();
        if (visuals?.HeadAccessories != null && visuals.HeadAccessories.Any())
        {
            foreach (var acc in visuals.HeadAccessories)
            {
                headAccessories.Add(new { remote_id = acc.Id, accessory_id = acc.Id });
            }
        }
        else
        {
            var defaultHair = gender == 1 ? 10113u : 10089u;
            headAccessories.Add(new { remote_id = defaultHair, accessory_id = defaultHair });
        }

        var ornaments = new List<object>();
        if (visuals?.Ornaments != null)
        {
            foreach (var o in visuals.Ornaments)
            {
                ornaments.Add(new { remote_id = o.Id, id = o.Id });
            }
        }

        var decals = new List<object>();
        if (visuals?.Decals != null)
        {
            foreach (var d in visuals.Decals)
            {
                decals.Add(new { sdb_id = d.SdbId, color = d.Color, transform = d.Transform });
            }
        }

        return new Dictionary<string, object>
        {
            ["0"] = new
            {
                id = 0,
                character_guid = characterId,
                gender = gender,
                voice_set_id = voiceSet,
                head_id = headId,
                eye_id = eyeId,
                eye_color_id = eyeColorId,
                skin_color_id = skinColorId,
                hair_color_id = hairColorId,
                facial_hair_color_id = facialHairColorId,
                warpaint_colors = warpaintColors,
                head_accessories = headAccessories,
                ornaments = ornaments,
                decals = decals
            }
        };
    }

    [Route("api/v2/characters/{characterId}/visual_loadouts/0/purchase_and_update")]
    [HttpPost]
    [Produces("application/json")]
    public object PurchaseAndUpdateVisualLoadout(string characterId, [FromBody] VisualLoadoutUpdateRequest? request)
    {
        if (request == null)
        {
            return BadRequest();
        }

        if (!ulong.TryParse(characterId, out var charGuid))
        {
            return BadRequest(new { error = "Invalid character id" });
        }

        var character = _charactersRepository.GetCharacter(charGuid);
        if (character == null)
        {
            return NotFound(new { error = "Character not found" });
        }

        var visuals = character.Visuals ?? new Visuals();
        visuals.Gender = request.Gender;
        visuals.Head = new Item { Id = (int)request.HeadId };
        visuals.Eyes = new Item { Id = (int)request.EyeId };
        visuals.VoiceSet = new Item { Id = (int)request.VoiceSetId };
        var skinCol = VisualPaletteResolver.ResolveSkinColor((int)request.SkinColorId, request.Gender);
        var hairCol = VisualPaletteResolver.ResolveHairColor((int)request.HairColorId);
        var facialHairCol = VisualPaletteResolver.ResolveHairColor((int)request.FacialHairColorId);
        var eyeCol = VisualPaletteResolver.ResolveEyeColor((int)request.EyeColorId);
        var lipCol = VisualPaletteResolver.ResolveLipColor(1);

        visuals.SkinColor = new ColoredItem { Id = (int)request.SkinColorId, Value = new ColorValue { Color = skinCol } };
        visuals.HairColor = new ColoredItem { Id = (int)request.HairColorId, Value = new ColorValue { Color = hairCol } };
        visuals.FacialHairColor = new ColoredItem { Id = (int)request.FacialHairColorId, Value = new ColorValue { Color = facialHairCol } };
        visuals.EyeColor = new ColoredItem { Id = (int)request.EyeColorId, Value = new ColorValue { Color = eyeCol } };
        visuals.LipColor ??= new ColoredItem { Id = 1, Value = new ColorValue { Color = lipCol } };

        visuals.HeadAccessories = (request.HeadAccessories ?? []).Where(a => a.RemoteId != 0).Select(a => new ColoredItem
        {
            Id = (int)a.RemoteId,
            Value = new ColorValue { Color = 0 }
        }).ToList();

        visuals.Ornaments = request.Ornaments?.Where(o => o.RemoteId != 0).Select(o => new ColoredItem
        {
            Id = (int)o.RemoteId,
            Value = new ColorValue { Color = 0 }
        }).ToList() ?? [];

        visuals.Decals = request.Decals?.Select(d => new ColoredTransformableSdbItem
        {
            SdbId = (int)d.SdbId,
            Color = d.Color,
            Transform = d.Transform != null
                ? d.Transform.Select(t => Convert.ToDecimal(t?.ToString(), System.Globalization.CultureInfo.InvariantCulture)).ToList()
                : []
        }).ToList() ?? [];

        if (request.WarpaintColors != null && request.WarpaintColors.Count > 0)
        {
            visuals.Warpaint = request.WarpaintColors;
        }

        if (request.WarpaintId.HasValue && request.WarpaintId.Value > 0)
        {
            visuals.WarpaintId = (int)request.WarpaintId.Value;
            if (visuals.Warpaint == null || !visuals.Warpaint.Any() || VisualPaletteResolver.IsDummyPinkWarpaint(visuals.Warpaint, null))
            {
                visuals.Warpaint = VisualPaletteResolver.GetDefaultWarpaint((int)request.WarpaintId.Value).Colors;
            }
        }

        if (visuals.HeadAccessories.Any())
        {
            visuals.Hair = new HairItem
            {
                Id = visuals.HeadAccessories.First().Id,
                Color = new ColorItem
                {
                    Id = (int)request.HairColorId,
                    Value = hairCol
                }
            };
        }
        else
        {
            visuals.Hair = new HairItem
            {
                Id = 0,
                Color = new ColorItem
                {
                    Id = (int)request.HairColorId,
                    Value = hairCol
                }
            };
        }

        _charactersRepository.UpdateVisuals(character.CharacterGuid, visuals, request.Gender);
        Log.Information(
            "CharactersController: Purchased and updated visuals for {Guid} (gender={Gender}, head={HeadId}, eyes={EyeId}, skinColor={SkinColorId}, hairColor={HairColorId})",
            charGuid,
            request.Gender,
            request.HeadId,
            request.EyeId,
            request.SkinColorId,
            request.HairColorId);

        return new { success = true };
    }
}

public class VisualLoadoutUpdateRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("gender")]
    public int Gender { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("head_id")]
    public uint HeadId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("eye_id")]
    public uint EyeId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("voice_set_id")]
    public uint VoiceSetId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("eye_color_id")]
    public uint EyeColorId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("skin_color_id")]
    public uint SkinColorId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("hair_color_id")]
    public uint HairColorId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("facial_hair_color_id")]
    public uint FacialHairColorId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("head_accessories")]
    public List<VisualLoadoutItemRef> HeadAccessories { get; set; } = [];

    [System.Text.Json.Serialization.JsonPropertyName("ornaments")]
    public List<VisualLoadoutItemRef> Ornaments { get; set; } = [];

    [System.Text.Json.Serialization.JsonPropertyName("decals")]
    public List<VisualLoadoutDecalRef> Decals { get; set; } = [];

    [System.Text.Json.Serialization.JsonPropertyName("warpaint_colors")]
    public List<long>? WarpaintColors { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("warpaint_id")]
    public uint? WarpaintId { get; set; }
}

public class VisualLoadoutItemRef
{
    [System.Text.Json.Serialization.JsonPropertyName("remote_id")]
    public uint RemoteId { get; set; }
}

public class VisualLoadoutDecalRef
{
    [System.Text.Json.Serialization.JsonPropertyName("sdb_id")]
    public uint SdbId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("color")]
    public uint Color { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("transform")]
    public object[]? Transform { get; set; }
}

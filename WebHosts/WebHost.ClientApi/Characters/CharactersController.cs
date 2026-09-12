using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Characters.Models;

namespace WebHost.ClientApi.Characters;

[ApiController]
public class CharactersController : ControllerBase
{
    private readonly ICharactersRepository _charactersRepository;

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
        return _charactersRepository.GetPlayerCharacters();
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

        var data = new CharacterData
                   {
                       Key = "76336_0",        // ToDo: Game is pushing this through QueryStrings, why?
                       Namespace = "bfAbiMap", // ToDo: Game is pushing this through QueryStrings, why?
                       Value = "0,1,2,3"       // ToDo: What are these?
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
        if (string.IsNullOrEmpty(characterName?.Name) || !_charactersRepository.IsNameAvailable(characterName.Name))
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

        var character = _charactersRepository.CreateCharacter(characterCreateData);

        return new
        {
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
}
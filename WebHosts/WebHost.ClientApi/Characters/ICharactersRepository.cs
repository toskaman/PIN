#nullable enable

using System.Collections.Generic;
using WebHost.ClientApi.Characters.Models;

namespace WebHost.ClientApi.Characters;

public interface ICharactersRepository
{
    CharactersList GetCharacters();
    CharactersList GetPlayerCharacters();

    Character? GetCharacter(ulong characterGuid);

    Character CreateCharacter(CharacterCreate createData);

    bool DeleteCharacter(ulong characterGuid);

    bool IsNameAvailable(string name);

    InventoriesBag GetBag(ulong characterGuid);

    IEnumerable<Items> GetGearItems(ulong characterGuid);

    bool UpdateGear(ulong characterGuid, IEnumerable<Gear> gear);

    bool AddBagItem(ulong characterGuid, Items item);
    bool AddBagItems(ulong characterGuid, IEnumerable<Items> items);

    bool ConsumeBagItem(ulong characterGuid, uint sdbId, uint quantity = 1);

    bool UpdateCurrencies(ulong characterGuid, uint crystite, uint redBeans);

    bool UpdateVisuals(ulong characterGuid, Visuals visuals, int? gender = null);

    bool SaveCharacterSession(ulong characterGuid, int additionalTimePlayedSecs, float x, float y, float z, uint zoneId, uint health, uint experience);

    bool UpdateCharacterFrame(ulong characterGuid, int frameSdbId);

    bool SaveFramePerks(ulong characterGuid, string frameId, List<uint> perks);

    List<uint> GetFramePerks(ulong characterGuid, string frameId);

    /// <summary>Round 7: assigns a character to an account.</summary>
    bool SetAccount(ulong characterGuid, string accountUid);
}
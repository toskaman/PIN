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

    bool ConsumeBagItem(ulong characterGuid, uint sdbId, uint quantity = 1);

    bool UpdateCurrencies(ulong characterGuid, uint crystite, uint redBeans);

    bool SaveCharacterSession(ulong characterGuid, int additionalTimePlayedSecs, float x, float y, float z, uint zoneId, uint health, uint experience);
}
using AeroMessages.Common;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata.Encounters;
using GliderChallenge = GameServer.Systems.Encounters.Encounters.GliderChallenge;
using LgvRace = GameServer.Systems.Encounters.Encounters.LgvRace;

namespace GameServer.Systems.Encounters;

public class Factory(IShard shard)
{
    public void SpawnEncounter(IEncounterDef def, CharacterEntity initiator)
    {
        var guid = shard.GetNextGuid((byte)Controller.Encounter);

        switch (def)
        {
            case LgvRaceDef lgvRace:
                shard.EncounterMan.Add(guid, new LgvRace(shard, guid, initiator.Player, lgvRace));
                break;
            case GliderChallengeDef gliderChallenge:
                shard.EncounterMan.Add(guid, new GliderChallenge(shard, guid, initiator.Player, gliderChallenge));
                break;
        }
    }
}
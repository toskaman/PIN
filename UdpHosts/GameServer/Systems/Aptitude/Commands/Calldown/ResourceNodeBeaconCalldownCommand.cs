using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Resources;

namespace GameServer.Systems.Aptitude.Commands.Calldown;

public class ResourceNodeBeaconCalldownCommand : Command, ICommand
{
    private ResourceNodeBeaconCalldownCommandDef Params;

    public ResourceNodeBeaconCalldownCommand(ResourceNodeBeaconCalldownCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var caller = context.Self;
        var request = context.Abilities.TryConsumeResourceNodeBeaconCalldownRequest(caller.EntityId);
        if (request != null)
        {
            var encounterMan = context.Shard.EncounterMan;
            var position = request.Position;
            uint zoneId = (caller as CharacterEntity)?.Player?.CurrentZone?.ID ?? 448;
            uint nodeType = ResourceVeinService.ResolveNodeTypeAtPosition(zoneId, position);
            encounterMan.CreateThumper(nodeType, position, caller as CharacterEntity, Params);

            if (caller is CharacterEntity character && character.Player?.Inventory != null)
            {
                uint beaconId = Params.ResourceNodeBeaconId != 0 ? Params.ResourceNodeBeaconId : 766269;
                character.Player.Inventory.ConsumeItemOrResource(beaconId, 1);
            }

            result.SetPass();
            return;
        }
        else
        {
            result.SetFail();
            return;
        }
    }
}
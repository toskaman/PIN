using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Calldown;

public class DeployableCalldownCommand : Command, ICommand
{
    private DeployableCalldownCommandDef Params;

    public DeployableCalldownCommand(DeployableCalldownCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var caller = context.Self;
        var request = context.Abilities.TryConsumeDeployableCalldownRequest(caller.EntityId);
        if (request != null)
        {
            var entityMan = context.Shard.EntityMan;
            var typeId = Params.DeployableType != 0 ? Params.DeployableType : request.DeployableId;
            var position = request.Position;
            var orientation = request.Rotation;
            var character = caller as CharacterEntity;
            var useOwnerFaction = Params.UseOwnerFaction != 0;
            var overrideFaction = Params.OverrideFactionId;
            entityMan.SpawnDeployable(typeId, position, orientation, character, useOwnerFaction, overrideFaction);

            if (character?.Player?.Inventory != null && request.DeployableId != 0)
            {
                var root = SDBInterface.GetRootItem(request.DeployableId);
                if (root == null || root.ItemSubtype != 81)
                {
                    character.Player.Inventory.ConsumeItemOrResource(request.DeployableId, 1);
                }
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
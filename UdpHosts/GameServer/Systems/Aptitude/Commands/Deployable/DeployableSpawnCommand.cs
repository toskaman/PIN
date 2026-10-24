using System.Numerics;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Deployable;

public class DeployableSpawnCommand : Command, ICommand
{
    public DeployableSpawnCommandDef Params;

    public DeployableSpawnCommand(DeployableSpawnCommandDef par)
    : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Self;

        // AUDIT: from a projectile impact (Supply Station, SIN Beacon, Remote Explosive... are thrown) the deployable
        // appears where the projectile landed, not at the thrower
        var position = context.ExecutionHint == ExecutionHint.Projectile ? context.InitPosition : target.Position;
        var orientation = Quaternion.Identity;

        // AUDIT: the type is server-only (27 of 356 in the aptgss dump); the others come from the evidence-based
        // reconstruction (research/audit/DEPLOYABLE_SPAWN.md)
        uint reconstructed = Params.DeployableTypeId is null or 0 ? StaticDB.DeployableSpawnParams.TypeFor(Params.Id) : 0;
        if ((Params.DeployableTypeId != null && Params.DeployableTypeId != 0) || reconstructed != 0)
        {
            var typeId = reconstructed != 0 ? reconstructed : (uint)Params.DeployableTypeId!;
            var owner = (context.Initiator as CharacterEntity) ?? (context.Self as CharacterEntity);
            var entity = context.Shard.EntityMan.SpawnDeployable(typeId, position, orientation, owner, true);

            if (entity == null)
            {
                Logger.Warning("{Command} {CommandId}, Failed to spawn?", nameof(DeployableSpawnCommand), Params.Id);
                result.SetPass();
                return;
            }

            if (Params.Lifetime != null && Params.Lifetime != 0)
            {
                context.Shard.EntityMan.SetRemainingLifetime(entity, (uint)Params.Lifetime);
            }

            result.SetPass();
            return;
        }
        else
        {
            Logger.Debug("Don't know which deployable to spawn in {Command} {CommandId}", nameof(DeployableSpawnCommand), Params.Id);
            result.SetPass();
            return;
        }
    }
}
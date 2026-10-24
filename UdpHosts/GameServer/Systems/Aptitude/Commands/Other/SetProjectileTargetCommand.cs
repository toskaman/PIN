using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Points the caster's live projectiles of ForAmmoType at the current target (homing missiles).
/// </summary>
public class SetProjectileTargetCommand : Command, ICommand
{
    private SetProjectileTargetCommandDef Params;

    public SetProjectileTargetCommand(SetProjectileTargetCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var owner = context.Initiator ?? context.Self;
        if (owner != null && context.Shard.ProjectileSim != null && context.Targets.TryPeek(out var t) && t != null)
        {
            context.Shard.ProjectileSim.SetProjectileTarget(owner.EntityId, Params.ForAmmoType, t.EntityId);
        }

        result.SetPass();
    }
}

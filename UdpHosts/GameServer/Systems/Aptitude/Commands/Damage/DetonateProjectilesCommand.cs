using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Damage;

/// <summary>
/// AUDIT: implemented. Detonates the caster's live projectiles of the ammo type (remote explosives, electrical storm).
/// </summary>
public class DetonateProjectilesCommand : Command, ICommand
{
    private DetonateProjectilesCommandDef Params;

    public DetonateProjectilesCommand(DetonateProjectilesCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var owner = context.Initiator as global::GameServer.Entities.Character.CharacterEntity ?? context.Self as global::GameServer.Entities.Character.CharacterEntity;
        if (owner != null && context.Shard.ProjectileSim != null)
        {
            context.Shard.ProjectileSim.DetonateProjectiles(owner, Params.AmmoTypeId);
        }

        result.SetPass();
    }
}

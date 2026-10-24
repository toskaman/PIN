using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Movement;

/// <summary>
/// AUDIT: implemented (no server parameters). Used in REMOVE chains of placed objects: drops the entity onto the
/// ground below it when physics is available.
/// </summary>
public class FallToGroundCommand : Command, ICommand
{
    private FallToGroundCommandDef Params;

    public FallToGroundCommand(FallToGroundCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.BaseEntity entity && context.Shard.Physics != null)
        {
            var ground = context.Shard.Physics.GetGroundHeight(entity.Position, probeUp: 1f, probeDown: 100f);
            if (ground.HasValue)
            {
                entity.Position = new System.Numerics.Vector3(entity.Position.X, entity.Position.Y, ground.Value);
            }
        }

        result.SetPass();
    }
}

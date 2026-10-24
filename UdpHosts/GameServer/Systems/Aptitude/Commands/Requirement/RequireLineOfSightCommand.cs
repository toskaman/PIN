using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Raycasts from Self (or the initiation position) to the current target; passes when nothing
/// but the target is hit. Passes when no physics world is loaded.
/// </summary>
public class RequireLineOfSightCommand : Command, ICommand
{
    private RequireLineOfSightCommandDef Params;

    public RequireLineOfSightCommand(RequireLineOfSightCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool ok = true;
        if (context.Shard.Physics != null && context.Targets.TryPeek(out var target) && target != null && context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            var from = (Params.UseInitPos != 0 ? context.InitPosition : c.Position) + new System.Numerics.Vector3(0, 0, 1.5f);
            var to = target.Position + new System.Numerics.Vector3(0, 0, 1.0f);
            var dir = to - from;
            float dist = dir.Length();
            if (dist > 0.01f)
            {
                var (hit, _, hitEnt) = context.Shard.Physics.TargetRayCast(from, dir / dist, c, dist);
                ok = !hit || hitEnt == target.EntityId;
            }
        }
        if (ok)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}

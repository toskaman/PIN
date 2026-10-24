using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Impact;

/// <summary>
/// AUDIT: implemented. Chooses the point placed objects are dropped at: the caster's aim point (Aimpos) or the
/// initiation position (Initiation); consumed by RequireInRange(Useoffset).
/// </summary>
public class SetTargetOffsetCommand : Command, ICommand
{
    private SetTargetOffsetCommandDef Params;

    public SetTargetOffsetCommand(SetTargetOffsetCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.Initiation != 0)
        {
            context.OffsetPosition = context.InitPosition;
        }
        else if (Params.Aimpos != 0 && context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            var dir = c.AimDirection.LengthSquared() > 0.001f ? System.Numerics.Vector3.Normalize(c.AimDirection) : System.Numerics.Vector3.UnitY;
            var origin = c.Position + new System.Numerics.Vector3(0, 0, 1.5f);
            var point = origin + (dir * 1.5f);
            if (context.Shard.Physics != null)
            {
                var (hit, hitPos, _) = context.Shard.Physics.TargetRayCast(origin, dir, c, 60f);
                if (hit)
                {
                    point = hitPos;
                }
            }

            context.OffsetPosition = point;
        }
        else
        {
            context.OffsetPosition = context.Self?.Position;
        }

        result.SetPass();
    }
}

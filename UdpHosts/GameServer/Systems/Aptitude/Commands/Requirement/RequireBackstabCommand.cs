using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes when Self is behind the current target: the angle between the target's facing and
/// the direction from the target to Self is larger than 180 - Backangle degrees.
/// </summary>
public class RequireBackstabCommand : Command, ICommand
{
    private RequireBackstabCommandDef Params;

    public RequireBackstabCommand(RequireBackstabCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool ok = false;
        if (context.Self != null && context.Targets.TryPeek(out var target) && target is global::GameServer.Entities.BaseEntity te)
        {
            var facing = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, te.Orientation);
            var toSelf = context.Self.Position - te.Position;
            facing.Z = 0;
            toSelf.Z = 0;
            if (facing.LengthSquared() > 0.0001f && toSelf.LengthSquared() > 0.0001f)
            {
                float cos = System.Numerics.Vector3.Dot(System.Numerics.Vector3.Normalize(facing), System.Numerics.Vector3.Normalize(toSelf));
                float angle = System.MathF.Acos(System.Math.Clamp(cos, -1f, 1f)) * 180f / System.MathF.PI;
                float back = Params.Backangle > 0 ? Params.Backangle : 90f;
                ok = angle >= 180f - back;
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

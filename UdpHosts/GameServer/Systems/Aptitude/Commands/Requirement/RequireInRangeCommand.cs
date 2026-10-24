using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Distance check between Self and the current target (or the SetTargetOffset point when
/// Useoffset is set, falling back to the initiation position).
/// </summary>
public class RequireInRangeCommand : Command, ICommand
{
    private RequireInRangeCommandDef Params;

    public RequireInRangeCommand(RequireInRangeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var self = context.Self;
        System.Numerics.Vector3 other;
        if (Params.Useoffset != 0)
        {
            other = context.OffsetPosition ?? context.InitPosition;
        }
        else if (context.Targets.TryPeek(out var t) && t != null)
        {
            other = t.Position;
        }
        else
        {
            other = context.InitPosition;
        }

        bool ok = self != null && System.Numerics.Vector3.Distance(self.Position, other) <= Params.Range;
        if (Params.Negate != 0)
        {
            ok = !ok;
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

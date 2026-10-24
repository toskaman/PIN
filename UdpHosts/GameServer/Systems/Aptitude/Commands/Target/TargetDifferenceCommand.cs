using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetDifferenceCommand : Command, ICommand
{
    private TargetDifferenceCommandDef Params;

    public TargetDifferenceCommand(TargetDifferenceCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params == null)
        {
            result.SetPass(StatusCode.None);
            return;
        }

        // Difference: targets in FormerTargets that are NOT in current Targets
        var currentIds = new System.Collections.Generic.HashSet<ulong>(System.Linq.Enumerable.Select(context.Targets, t => t.EntityId));
        var diff = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(context.FormerTargets, f => !currentIds.Contains(f.EntityId)));

        if (Params.ReplaceFormer == 1)
        {
            context.FormerTargets = new AptitudeTargets([.. diff]);
        }
        else
        {
            context.Targets = new AptitudeTargets([.. diff]);
        }

        if (Params.SwapCurrentFormer == 1)
        {
            (context.Targets, context.FormerTargets) = (context.FormerTargets, context.Targets);
        }

        result.SetPass(StatusCode.None);
    }

    public override void Reset(Context context)
    {
        return;
    }
}
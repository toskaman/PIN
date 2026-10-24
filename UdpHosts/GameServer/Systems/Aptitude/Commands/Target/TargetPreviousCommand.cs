using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetPreviousCommand : Command, ICommand
{
    private TargetPreviousCommandDef Params;

    public TargetPreviousCommand(TargetPreviousCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // Restore former targets as current: swap semantics (replace, not append).
        // FormerTargets were set by TargetByObjectType/TargetByRange etc. which save the previous list.
        var former = context.FormerTargets;
        context.FormerTargets = context.Targets; // stash what was current into former
        context.Targets = former;                // promote former to current

        if (Params.Clearformer == 1)
        {
            context.FormerTargets.Clear();
        }

        result.SetPass(StatusCode.None);
    }

    public override void Reset(Context context)
    {
        return;
    }
}
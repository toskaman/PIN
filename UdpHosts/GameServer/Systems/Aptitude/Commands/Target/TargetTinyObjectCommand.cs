using GameServer.Entities.TinyObject;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetTinyObjectCommand : Command, ICommand
{
    private TargetTinyObjectCommandDef Params;

    public TargetTinyObjectCommand(TargetTinyObjectCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var previousTargets = context.Targets;
        var newTargets = new AptitudeTargets();

        foreach (var target in previousTargets)
        {
            if (target is TinyObjectEntity)
            {
                newTargets.Push(target);
            }
        }

        if (newTargets.Count == 0 && previousTargets.Count == 0)
        {
            if (context.Self is TinyObjectEntity selfTiny)
            {
                newTargets.Push(selfTiny);
            }
            else if (context.Initiator is TinyObjectEntity initTiny)
            {
                newTargets.Push(initTiny);
            }
        }

        context.FormerTargets = previousTargets;
        context.Targets = newTargets;

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }
}
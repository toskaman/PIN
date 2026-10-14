using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT: implemented (no server parameters). Keeps only NPC characters (drops players, deployables, vehicles).
/// </summary>
public class TargetByNPCCommand : Command, ICommand
{
    private TargetByNPCCommandDef Params;

    public TargetByNPCCommand(TargetByNPCCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var kept = new AptitudeTargets();
        foreach (var t in context.Targets)
        {
            if (t is global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: false })
            {
                kept.Push(t);
            }
        }

        context.FormerTargets = context.Targets;
        context.Targets = kept;
        result.SetPass();
    }
}

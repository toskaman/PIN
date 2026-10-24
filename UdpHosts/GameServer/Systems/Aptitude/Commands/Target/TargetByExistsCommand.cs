using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT: implemented (no server parameters). Keeps only the targets that still exist in the shard (used by
/// effect UPDATE chains of deployables/turrets that hold on to a target over time).
/// </summary>
public class TargetByExistsCommand : Command, ICommand
{
    private TargetByExistsCommandDef Params;

    public TargetByExistsCommand(TargetByExistsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var kept = new AptitudeTargets();
        foreach (var t in context.Targets)
        {
            if (t != null && context.Shard.Entities.ContainsKey(t.EntityId))
            {
                kept.Push(t);
            }
        }

        context.FormerTargets = context.Targets;
        context.Targets = kept;
        result.SetPass();
    }
}

using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT: adds the combat target of Self (an NPC/turret-driven weapon) to the targets; fails when it has none.
/// </summary>
public class TargetAiTargetCommand : Command, ICommand
{
    private TargetAiTargetCommandDef Params;

    public TargetAiTargetCommand(TargetAiTargetCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        ulong targetId = context.Self != null ? context.Shard.AI?.GetTarget(context.Self.EntityId) ?? 0 : 0;
        if (targetId != 0 && context.Shard.Entities.TryGetValue(targetId, out var entity) && entity is IAptitudeTarget target)
        {
            context.Targets.Push(target);
            result.SetPass();
            return;
        }

        result.SetFail();
    }
}

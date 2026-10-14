using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetByEffectCommand : Command, ICommand
{
    private TargetByEffectCommandDef Params;

    public TargetByEffectCommand(TargetByEffectCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var previousTargets = context.Targets;
        var newTargets = new AptitudeTargets();

        IEnumerable<IAptitudeTarget> candidates = previousTargets;
        if (Params.FilterList == 0 && previousTargets.Count == 0)
        {
            if (context.Shard?.Entities != null && context.Shard.Entities.Count > 0)
            {
                candidates = context.Shard.Entities.Values.OfType<IAptitudeTarget>();
            }
            else if (context.Self != null)
            {
                candidates = [context.Self];
            }
        }

        foreach (IAptitudeTarget target in candidates)
        {
            if (target == null)
            {
                continue;
            }

            bool hasMatchingEffect = TargetHasEffect(target, context);
            if (Params.Negate == 1)
            {
                hasMatchingEffect = !hasMatchingEffect;
            }

            if (hasMatchingEffect)
            {
                newTargets.Push(target);
            }
        }

        context.FormerTargets = previousTargets;
        context.Targets = newTargets;

        if (Params.FailNoTargets == 1 && context.Targets.Count == 0)
        {
            result.SetFail();
            return;
        }

        result.SetPass();
    }

    private bool TargetHasEffect(IAptitudeTarget target, Context context)
    {
        uint minStacks = Params.StackCount > 0 ? Params.StackCount : 1;
        foreach (EffectState active in target.GetActiveEffects())
        {
            if (active?.Effect == null)
            {
                continue;
            }

            if (active.Effect.Id == Params.EffectId && active.Stacks >= minStacks)
            {
                if (Params.SameInitiator == 1 && context.Initiator?.EntityId != active.Context?.Initiator?.EntityId)
                {
                    continue;
                }

                return true;
            }
        }

        return false;
    }

    public override void Reset(Context context)
    {
    }
}
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class RequireHasEffectCommand : Command, ICommand
{
    private RequireHasEffectCommandDef Params;

    public RequireHasEffectCommand(RequireHasEffectCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool hasEffect = false;

        // If executing inside a DurationEffect or UpdateEffect chain, the condition evaluates the bearer (Self).
        if (context.ExecutionHint is ExecutionHint.DurationEffect or ExecutionHint.UpdateEffect)
        {
            if (context.Self != null && CheckEntityHasEffect(context.Self, Params.EffectId, Params.StackCount, Params.SameInitiator, context.Initiator))
            {
                hasEffect = true;
            }
            else if (context.Targets.Count > 0)
            {
                hasEffect = CheckAllTargetsHaveEffect(context.Targets, Params.EffectId, Params.StackCount, Params.SameInitiator, context.Initiator);
            }
        }
        else
        {
            // Ability or other execution chain.
            // If targets are present and at least one is a CharacterEntity (combatant/target with effects), evaluate targets.
            // If targets are only inanimate interactives/deployables (or empty), evaluate Self.
            bool targetsEvaluated = false;
            if (context.Targets.Count > 0)
            {
                bool hasCharacterTarget = false;
                foreach (var t in context.Targets)
                {
                    if (t is CharacterEntity)
                    {
                        hasCharacterTarget = true;
                        break;
                    }
                }

                if (hasCharacterTarget)
                {
                    hasEffect = CheckAllTargetsHaveEffect(context.Targets, Params.EffectId, Params.StackCount, Params.SameInitiator, context.Initiator);
                    targetsEvaluated = true;
                }
            }

            if (!targetsEvaluated && context.Self != null)
            {
                hasEffect = CheckEntityHasEffect(context.Self, Params.EffectId, Params.StackCount, Params.SameInitiator, context.Initiator);
            }
        }

        bool cmdResult = hasEffect;
        if (Params.Negate == 1)
        {
            cmdResult = !cmdResult;
        }

        if (cmdResult)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }

        return;
    }

    private static bool CheckEntityHasEffect(IAptitudeTarget target, uint effectId, uint minStacks, byte sameInitiator, IAptitudeTarget initiator)
    {
        if (target == null)
        {
            return false;
        }

        foreach (EffectState active in target.GetActiveEffects())
        {
            if (active == null)
            {
                continue;
            }

            if (active.Effect.Id == effectId && active.Stacks >= minStacks)
            {
                if (sameInitiator == 1 && initiator?.EntityId != active.Context?.Initiator?.EntityId)
                {
                    continue;
                }

                return true;
            }
        }

        return false;
    }

    private static bool CheckAllTargetsHaveEffect(AptitudeTargets targets, uint effectId, uint minStacks, byte sameInitiator, IAptitudeTarget initiator)
    {
        if (targets == null || targets.Count == 0)
        {
            return false;
        }

        foreach (IAptitudeTarget target in targets)
        {
            if (!CheckEntityHasEffect(target, effectId, minStacks, sameInitiator, initiator))
            {
                return false;
            }
        }

        return true;
    }

    public override void Reset(Context context)
    {
        return;
    }
}
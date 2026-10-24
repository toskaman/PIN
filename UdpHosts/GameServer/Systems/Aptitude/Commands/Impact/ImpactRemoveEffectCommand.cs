using System.Linq;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Impact;

/// <summary>
/// Removes an effect from Self (RemoveFromSelf) or from the current targets.
/// AUDIT pass 9: the instance whose own APPLY chain is running is not removed. Effects 3419 (glider launch) and 8097
/// (glider pad push) run "ImpactRemoveEffect(own id)" in their APPLY chain, yet the retail capture shows both living
/// their full duration (3419: 647–850 ms for a 750 ms TimeDuration, 7 of 7 launches); the command clears an older
/// instance, not the one being applied. Removing the new instance made the glider launch end at once.
/// </summary>
public class ImpactRemoveEffectCommand : Command, ICommand
{
    private ImpactRemoveEffectCommandDef Params;

    public ImpactRemoveEffectCommand(ImpactRemoveEffectCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.EffectId != null)
        {
            uint effectId = (uint)Params.EffectId;
            if (Params.RemoveFromSelf != null && Params.RemoveFromSelf == true)
            {
                RemoveOther(context, context.Self, effectId);
            }
            else
            {
                foreach (IAptitudeTarget target in context.Targets)
                {
                    RemoveOther(context, target, effectId);
                }
            }
        }
        else
        {
            var activefx = context.Self.GetActiveEffects();
            string effectIds = string.Join(", ", activefx.Where(ae => ae?.Effect != null).Select(ae => ae.Effect.Id));
            Logger.Debug("Active Effects (Self): {Message}", effectIds);
            Logger.Debug("Don't know which effect to remove for {Command} {CommandId}", nameof(ImpactRemoveEffectCommand), Params.Id);
        }

        result.SetPass();
        return;
    }

    private static void RemoveOther(Context context, IAptitudeTarget target, uint effectId)
    {
        if (target == null)
        {
            return;
        }

        foreach (var state in target.GetActiveEffects())
        {
            if (state?.Effect != null && state.Effect.Id == effectId && !(context.ExecutionHint == ExecutionHint.ApplyEffect && ReferenceEquals(state, context.EffectState)))
            {
                context.Abilities.DoRemoveEffect(state);
                return;
            }
        }
    }
}
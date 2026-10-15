using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Effect;

public class ApplyClientStatusEffectCommand : Command, ICommand
{
    private readonly ApplyClientStatusEffectCommandDef Params;

    public ApplyClientStatusEffectCommand(ApplyClientStatusEffectCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var effectId = Params.StatusEffectId;
        if (effectId == 0)
        {
            result.SetPass();
            return;
        }

        var effectContext = new Context(context.Shard, context.Initiator)
        {
            ExecutionId = context.ExecutionId,
            InitTime = context.InitTime,
            ClientClockOffset = context.ClientClockOffset,
            ExecutionHint = ExecutionHint.ApplyEffect
        };

        if (Params.ApplyToSelf == 1)
        {
            context.Abilities.DoApplyEffect(effectId, context.Self, effectContext);
        }
        else if (context.Targets.Count > 0)
        {
            foreach (IAptitudeTarget target in context.Targets)
            {
                context.Abilities.DoApplyEffect(effectId, target, effectContext);
            }
        }
        else
        {
            context.Abilities.DoApplyEffect(effectId, context.Self, effectContext);
        }

        result.SetPass();
    }
}
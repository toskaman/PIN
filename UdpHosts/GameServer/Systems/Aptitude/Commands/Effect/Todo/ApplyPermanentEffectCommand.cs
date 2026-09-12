using GameServer.Enums;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Effect;

public class ApplyPermanentEffectCommand : Command, ICommand
{
    private readonly ApplyPermanentEffectCommandDef Params;

    public ApplyPermanentEffectCommand(ApplyPermanentEffectCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var effectId = Params.EffectId;
        if (effectId == 0)
        {
            result.SetPass();
            return;
        }

        var effectContext = new Context(context.Shard, context.Initiator)
        {
            ExecutionId = context.ExecutionId,
            InitTime = context.InitTime,
            ExecutionHint = ExecutionHint.ApplyEffect,
        };

        if (context.Targets.Count > 0)
        {
            foreach (var target in context.Targets)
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
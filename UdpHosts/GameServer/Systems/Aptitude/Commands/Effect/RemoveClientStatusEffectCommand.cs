using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Effect;

public class RemoveClientStatusEffectCommand : Command, ICommand
{
    private readonly RemoveClientStatusEffectCommandDef Params;

    public RemoveClientStatusEffectCommand(RemoveClientStatusEffectCommandDef par)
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

        if (Params.ApplyToSelf == 1)
        {
            context.Abilities.DoRemoveEffect(context.Self, effectId);
        }
        else if (context.Targets.Count > 0)
        {
            foreach (IAptitudeTarget target in context.Targets)
            {
                context.Abilities.DoRemoveEffect(target, effectId);
            }
        }
        else
        {
            context.Abilities.DoRemoveEffect(context.Self, effectId);
        }

        result.SetPass();
    }
}
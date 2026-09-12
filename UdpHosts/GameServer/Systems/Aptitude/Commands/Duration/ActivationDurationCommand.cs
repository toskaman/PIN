using GameServer.Entities;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Duration;

public class ActivationDurationCommand : Command, ICommand
{
    private readonly ActivationDurationCommandDef Params;

    public ActivationDurationCommand(ActivationDurationCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var isAbilityActivated = context.AbilityId == Params.AbilityId;

        if (Params.Activated == 1 && isAbilityActivated)
        {
            if (context.Targets.Count > 0)
            {
                var interactionEntity = context.Targets.Peek();
                if (interactionEntity is BaseEntity entity)
                {
                    var durationMs = entity.GetInteractionDuration();
                    var currentMs = context.Shard.CurrentTime;
                    var initMs = context.InitTime;

                    if (durationMs > 0 && currentMs < initMs + durationMs)
                    {
                        result.SetPass();
                    }
                    else if (durationMs == 0)
                    {
                        result.SetPass();
                    }
                    else
                    {
                        result.SetFail();
                    }

                    return;
                }
            }

            result.SetFail();
            return;
        }
        else if (Params.Activated == 0 && !isAbilityActivated)
        {
            result.SetPass();
            return;
        }
        else
        {
            result.SetFail();
            return;
        }
    }
}

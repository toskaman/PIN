using GameServer.Entities;
using GameServer.Entities.Character;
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
        var isAbilityActivated = context.AbilityId == Params.AbilityId || (context.AbilityId == 0 && (context.Self as CharacterEntity)?.InteractionTarget != null);

        if (Params.Activated == 1 && isAbilityActivated)
        {
            BaseEntity entity = null;
            if (context.Targets.Count > 0)
            {
                entity = context.Targets.Peek() as BaseEntity;
            }
            else if (context.Self is CharacterEntity ch)
            {
                entity = ch.InteractionTarget as BaseEntity;
            }

            if (entity != null)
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

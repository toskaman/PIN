using System;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class TimeCooldownCommand : Command, ICommand
{
    private readonly TimeCooldownCommandDef Params;

    public TimeCooldownCommand(TimeCooldownCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is CharacterEntity character)
        {
            uint curTime = context.Shard.CurrentTime;

            if (Params.CheckLocal != 0 && context.AbilityId != 0)
            {
                if (character.AbilityCooldowns.TryGetValue(context.AbilityId, out uint end) && end > curTime)
                {
                    result.SetFail();
                    return;
                }
            }

            if (Params.Duration > 0 && context.AbilityId != 0)
            {
                uint endTime = curTime + Params.Duration;
                character.AbilityCooldowns[context.AbilityId] = endTime;

                if (character.Character_CombatView != null)
                {
                    character.Character_CombatView.AbilityCooldownEndMs_0Prop = endTime;
                }
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
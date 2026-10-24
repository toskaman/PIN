using System;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Cooldown;

public class ReduceCooldownsCommand : Command, ICommand
{
    private ReduceCooldownsCommandDef Params;

    public ReduceCooldownsCommand(ReduceCooldownsCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var characters = context.Targets.OfType<CharacterEntity>().ToList();
        if (characters.Count == 0 && context.Self is CharacterEntity selfChar)
        {
            characters.Add(selfChar);
        }

        uint reductionMs = (uint)Math.Max(0, (int)MathF.Round(context.Register));
        if (reductionMs == 0)
        {
            reductionMs = 1000;
        }

        uint now = context.Shard.CurrentTime;

        foreach (var character in characters)
        {
            if (character.Character_CombatView != null)
            {
                character.Character_CombatView.AbilityCooldownEndMs_0Prop = Reduce(character.Character_CombatView.AbilityCooldownEndMs_0Prop, reductionMs, now);
                character.Character_CombatView.AbilityCooldownEndMs_1Prop = Reduce(character.Character_CombatView.AbilityCooldownEndMs_1Prop, reductionMs, now);
                character.Character_CombatView.AbilityCooldownEndMs_2Prop = Reduce(character.Character_CombatView.AbilityCooldownEndMs_2Prop, reductionMs, now);
                character.Character_CombatView.AbilityCooldownEndMs_3Prop = Reduce(character.Character_CombatView.AbilityCooldownEndMs_3Prop, reductionMs, now);
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }

    private static uint Reduce(uint currentEnd, uint reductionMs, uint now)
    {
        if (currentEnd <= now)
        {
            return currentEnd;
        }

        return (currentEnd > now + reductionMs) ? currentEnd - reductionMs : now;
    }
}
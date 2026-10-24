using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Cooldown;

public class ResetCooldownsCommand : Command, ICommand
{
    private ResetCooldownsCommandDef Params;

    public ResetCooldownsCommand(ResetCooldownsCommandDef par)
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

        foreach (var character in characters)
        {
            if (character.Character_CombatView != null)
            {
                character.Character_CombatView.AbilityCooldownEndMs_0Prop = 0;
                character.Character_CombatView.AbilityCooldownEndMs_1Prop = 0;
                character.Character_CombatView.AbilityCooldownEndMs_2Prop = 0;
                character.Character_CombatView.AbilityCooldownEndMs_3Prop = 0;
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }
}
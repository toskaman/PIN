using System;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Cooldown;

public class InflictCooldownCommand : Command, ICommand
{
    private readonly InflictCooldownCommandDef Params;

    public InflictCooldownCommand(InflictCooldownCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float cooldownMs = AbilitySystem.RegistryOp(context.Register, Params.LocalCooldown, (Operand)Params.DurationRegop);
        if (cooldownMs <= 0 && Params.LocalCooldown > 0)
        {
            cooldownMs = Params.LocalCooldown;
        }

        uint endTime = context.Shard.CurrentTime + (uint)Math.Max(0, (int)MathF.Round(cooldownMs));

        if (context.Self is CharacterEntity character && character.Character_CombatView != null)
        {
            switch (Params.MainSlot)
            {
                case 0:
                    character.Character_CombatView.AbilityCooldownEndMs_0Prop = endTime;
                    break;
                case 1:
                    character.Character_CombatView.AbilityCooldownEndMs_1Prop = endTime;
                    break;
                case 2:
                    character.Character_CombatView.AbilityCooldownEndMs_2Prop = endTime;
                    break;
                case 3:
                    character.Character_CombatView.AbilityCooldownEndMs_3Prop = endTime;
                    break;
                default:
                    character.Character_CombatView.AbilityCooldownEndMs_0Prop = endTime;
                    break;
            }
        }

        result.SetPass();
    }
}
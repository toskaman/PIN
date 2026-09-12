using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class ConsumeEnergyCommand : Command, ICommand
{
    private readonly ConsumeEnergyCommandDef Params;

    public ConsumeEnergyCommand(ConsumeEnergyCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float amount = AbilitySystem.RegistryOp(context.Register, Params.Amount, (Operand)Params.AmountRegop);
        if (amount <= 0f && Params.Amount > 0f)
        {
            amount = Params.Amount;
        }

        if (amount <= 0f)
        {
            result.SetPass();
            return;
        }

        if (Params.OnTargets != 0)
        {
            foreach (var target in context.Targets)
            {
                if (target is CharacterEntity charTarget)
                {
                    charTarget.ConsumeEnergy(amount);
                }
            }
        }
        else if (context.Self is CharacterEntity character)
        {
            character.ConsumeEnergy(amount);
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
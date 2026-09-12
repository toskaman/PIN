using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class RequireEnergyCommand : Command, ICommand
{
    private readonly RequireEnergyCommandDef Params;

    public RequireEnergyCommand(RequireEnergyCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float required = AbilitySystem.RegistryOp(context.Register, Params.Amount, (Operand)Params.AmountRegop);
        if (required <= 0f && Params.Amount > 0f)
        {
            required = Params.Amount;
        }

        bool hasEnough = true;
        if (context.Self is CharacterEntity character)
        {
            hasEnough = character.CurrentEnergy >= required;
        }

        if (Params.Negate != 0)
        {
            hasEnough = !hasEnough;
        }

        if (hasEnough)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }

    public override void Reset(Context context)
    {
    }
}
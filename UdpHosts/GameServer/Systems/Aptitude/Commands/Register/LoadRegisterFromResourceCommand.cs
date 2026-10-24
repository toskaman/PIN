using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Register;

public class LoadRegisterFromResourceCommand : Command, ICommand
{
    private LoadRegisterFromResourceCommandDef Params;

    public LoadRegisterFromResourceCommand(LoadRegisterFromResourceCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = (context.Self as CharacterEntity)
            ?? (context.Initiator as CharacterEntity)
            ?? ((context.Self as DeployableEntity)?.Owner as CharacterEntity);

        uint qty = 0;
        if (character?.Player?.Inventory != null)
        {
            qty = character.Player.Inventory.GetResourceQuantity(Params.ResourceId);
        }

        context.Register = AbilitySystem.RegistryOp(
            context.Register,
            qty,
            (Operand)Params.Regop);

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
    }
}
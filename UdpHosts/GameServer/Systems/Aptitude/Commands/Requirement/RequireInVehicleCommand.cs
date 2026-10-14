using GameServer.Entities.Character;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class RequireInVehicleCommand : Command, ICommand
{
    private RequireInVehicleCommandDef Params;

    public RequireInVehicleCommand(RequireInVehicleCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool cmdResult = false;

        var target = context.Self;

        if (target is CharacterEntity { AttachedToEntity: VehicleEntity vehicle } character)
        {
            cmdResult = (Params.Driver == 1 && vehicle.ControllingPlayer == character.Player)
                     || (Params.Passenger == 1 && vehicle.ControllingPlayer != character.Player);
        }
        else if (target is not CharacterEntity)
        {
            Logger.Debug("{Command} {CommandId} fails because target is not a Character - expected for non-Character entities sharing this ability/effect chain (e.g. turrets, deployables).", nameof(RequireInVehicleCommand), Params.Id);
        }

        if (Params.Negate == 1)
        {
            cmdResult = !cmdResult;
        }

        if (cmdResult)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }

        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}
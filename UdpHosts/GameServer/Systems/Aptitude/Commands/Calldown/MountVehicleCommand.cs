using GameServer.Entities.Character;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Calldown;

/// <summary>
/// AUDIT: reconstructed from chain context and the retail capture. Every MountVehicle follows an
/// AttemptToCalldownVehicle/CalldownVehicle in the LGV/MGV calldown chains; in the 2016-11-15 capture the client drives
/// the vehicle it just called down 0.3 s after VehicleCalldownRequest (Vehicle.Command.SetEffectsFlag on the new
/// vehicle). The caller is seated in the first free seat (the driver seat) of the vehicle spawned by this chain.
/// </summary>
public class MountVehicleCommand : Command, ICommand
{
    private MountVehicleCommandDef Params;

    public MountVehicleCommand(MountVehicleCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.SpawnedVehicle is VehicleEntity vehicle && context.Self is CharacterEntity character && !vehicle.IsEntitySeated(character))
        {
            vehicle.AddOccupant(character);
        }

        result.SetPass();
    }
}

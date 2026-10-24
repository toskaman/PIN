using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Damage;

/// <summary>
/// AUDIT: implemented. Converts Self's energy (at most MaxEnergyAllowed) into a damage value in the register
/// (energy / EnergyPerPoint), consuming it; fails below EnergyRequired.
/// </summary>
public class EnergyToDamageCommand : Command, ICommand
{
    private EnergyToDamageCommandDef Params;

    public EnergyToDamageCommand(EnergyToDamageCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is not global::GameServer.Entities.Character.CharacterEntity c)
        {
            result.SetFail();
            return;
        }

        float energy = c.CurrentEnergy;
        if (energy < Params.EnergyRequired)
        {
            result.SetFail();
            return;
        }

        float used = Params.MaxEnergyAllowed > 0 ? System.Math.Min(energy, Params.MaxEnergyAllowed) : energy;
        c.ConsumeEnergy(used);
        context.Register = Params.EnergyPerPoint > 0 ? used / Params.EnergyPerPoint : used;
        result.SetPass();
    }
}

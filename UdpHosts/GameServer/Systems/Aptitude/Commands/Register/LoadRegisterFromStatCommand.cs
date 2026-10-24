using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Register;

/// <summary>AUDIT: implemented. Loads a stat of Self (mostly MaxHealth) into the register.</summary>
public class LoadRegisterFromStatCommand : Command, ICommand
{
    private LoadRegisterFromStatCommandDef Params;

    public LoadRegisterFromStatCommand(LoadRegisterFromStatCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self != null)
        {
            float stat = AptitudeStatReader.Get(context.Self, (AptitudeStat)Params.Stat);
            context.Register = AbilitySystem.RegistryOp(context.Register, stat, (Operand)Params.Regop);
        }

        result.SetPass();
    }
}

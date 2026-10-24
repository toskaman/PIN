using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Register;

/// <summary>
/// AUDIT: implemented. Picks RegisterVal_[bonus] (the context bonus count, clamped to 0..10) and assigns it to the
/// register (the def has no Regop field, so the value is always ASSIGNed).
/// </summary>
public class LoadRegisterFromBonusCommand : Command, ICommand
{
    private LoadRegisterFromBonusCommandDef Params;

    public LoadRegisterFromBonusCommand(LoadRegisterFromBonusCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        int index = System.Math.Clamp(context.Bonus, 0, 10);
        float[] values = [Params.RegisterVal_0, Params.RegisterVal_1, Params.RegisterVal_2, Params.RegisterVal_3, Params.RegisterVal_4, Params.RegisterVal_5, Params.RegisterVal_6, Params.RegisterVal_7, Params.RegisterVal_8, Params.RegisterVal_9, Params.RegisterVal_10];
        context.Register = AbilitySystem.RegistryOp(context.Register, values[index], global::GameServer.Enums.Operand.ASSIGN);
        result.SetPass();
    }
}

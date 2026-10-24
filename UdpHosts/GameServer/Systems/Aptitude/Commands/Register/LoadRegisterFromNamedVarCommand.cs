using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Register;

/// <summary>
/// AUDIT: implemented. Loads a named variable into the register (UndeclValue when it was never assigned).
/// </summary>
public class LoadRegisterFromNamedVarCommand : Command, ICommand
{
    private LoadRegisterFromNamedVarCommandDef Params;

    public LoadRegisterFromNamedVarCommand(LoadRegisterFromNamedVarCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var store = global::GameServer.Systems.Aptitude.Commands.Other.NamedVariableAssignCommand.Store(context, Params.VarSrctype);
        var key = global::GameServer.Systems.Aptitude.Commands.Other.NamedVariableAssignCommand.Key(Params.MemberName, Params.NameId);
        float value = store.TryGetValue(key, out var v) ? v : Params.UndeclValue;
        context.Register = AbilitySystem.RegistryOp(context.Register, value, (global::GameServer.Enums.Operand)Params.Regop);
        result.SetPass();
    }
}

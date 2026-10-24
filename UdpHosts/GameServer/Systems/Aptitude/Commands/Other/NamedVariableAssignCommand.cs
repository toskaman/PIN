using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Writes a named variable (heat, fuse length, tesla count, ...) on the executing entity:
/// variable = op(register, Value) with Regop.
/// </summary>
public class NamedVariableAssignCommand : Command, ICommand
{
    private NamedVariableAssignCommandDef Params;

    public NamedVariableAssignCommand(NamedVariableAssignCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var store = Store(context, Params.VarSrctype);
        var key = Key(Params.MemberName, Params.NameId);
        float value = AbilitySystem.RegistryOp(context.Register, Params.Value, (global::GameServer.Enums.Operand)Params.Regop);
        store[key] = float.IsNaN(value) ? 0f : value;
        result.SetPass();
    }

    internal static string Key(string memberName, ushort nameId) => !string.IsNullOrEmpty(memberName) ? memberName.Trim('\0', ' ') : "#" + nameId;

    internal static System.Collections.Generic.Dictionary<string, float> Store(Context context, byte srcType)
    {
        // VarSrctype 1 (almost all defs) = the executing entity; other values fall back to the initiator.
        var owner = srcType == 1 ? context.Self : (context.Initiator ?? context.Self);
        return owner switch
        {
            global::GameServer.Entities.Character.CharacterEntity c => c.NamedVariables,
            _ => _fallback.GetValue(owner ?? (object)context, _ => new System.Collections.Generic.Dictionary<string, float>()),
        };
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, System.Collections.Generic.Dictionary<string, float>> _fallback = new();
}

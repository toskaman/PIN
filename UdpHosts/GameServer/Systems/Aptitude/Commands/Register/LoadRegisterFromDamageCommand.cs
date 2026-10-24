using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Register;

/// <summary>
/// AUDIT: implemented. Loads the last damage amount taken by Self (x Multiplier) into the register.
/// </summary>
public class LoadRegisterFromDamageCommand : Command, ICommand
{
    private LoadRegisterFromDamageCommandDef Params;

    public LoadRegisterFromDamageCommand(LoadRegisterFromDamageCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // In a triggered ability the register holds the triggering damage/healing (lifesteal-style chains);
        // otherwise the last damage Self took.
        float dmg = context.TriggerAmount > 0f ? context.TriggerAmount : (context.Self is global::GameServer.Entities.Character.CharacterEntity c ? c.LastDamageTakenAmount : 0f);
        float mult = Params.Multiplier != 0 ? Params.Multiplier : 1f;
        context.Register = AbilitySystem.RegistryOp(context.Register, dmg * mult, (global::GameServer.Enums.Operand)Params.Regop);
        result.SetPass();
    }
}

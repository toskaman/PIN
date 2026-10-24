using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Effect;

/// <summary>
/// AUDIT: documented pass. All 68 RegisterEffectTagTrigger commands sit in the spawn ability of pick-up deployables
/// (health / ammo / ultimate power-ups, the Engineer Supply Station, the Wintertide snowball pickup) as four commands
/// after a RegisterClientProximity(Radius=1) that grants the pick-up. Which effect tag they watch and which ability they
/// fire is server-only: the aptgss dump has no parameter for any of them and no capture or web source describes them.
/// The pick-up itself works through RegisterClientProximity; these triggers pass (APPROXIMATION_REGISTER).
/// </summary>
public class RegisterEffectTagTriggerCommand : Command, ICommand
{
    private RegisterEffectTagTriggerCommandDef Params;

    public RegisterEffectTagTriggerCommand(RegisterEffectTagTriggerCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        Logger.Debug("{Command} {CommandId}: no server parameters exist, passing", nameof(RegisterEffectTagTriggerCommand), Params?.Id);
        result.SetPass();
    }
}

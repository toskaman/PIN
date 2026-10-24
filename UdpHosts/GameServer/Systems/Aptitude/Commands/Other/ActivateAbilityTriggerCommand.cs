using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Placed right after the cooldown checks of active abilities, it broadcasts "an ability was
/// used" to the caster's registered triggers (Personal Shield, Ammo Deployer, Radiation Leak, ...).
/// </summary>
public class ActivateAbilityTriggerCommand : Command, ICommand
{
    private ActivateAbilityTriggerCommandDef Params;

    public ActivateAbilityTriggerCommand(ActivateAbilityTriggerCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.ExecutionHint == ExecutionHint.Ability)
        {
            context.Abilities.RaiseTrigger(context.Self, AbilityTriggerEvent.AbilityActivated);
        }

        result.SetPass();
    }
}

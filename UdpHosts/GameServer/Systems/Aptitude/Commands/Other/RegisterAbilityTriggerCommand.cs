using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: reconstructed where evidence exists. Registers the triggers of the ability being executed from
/// AbilitySystem.Reconstruction (battleframe specialties whose fired abilities are named in the SDB). Other
/// registrations carry no surviving server data and do nothing.
/// </summary>
public class RegisterAbilityTriggerCommand : Command, ICommand
{
    private RegisterAbilityTriggerCommandDef Params;

    public RegisterAbilityTriggerCommand(RegisterAbilityTriggerCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        context.Abilities.RegisterReconstructedTriggers(context.Self, context.AbilityId);
        result.SetPass();
    }
}

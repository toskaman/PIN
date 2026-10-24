using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Initiate;

public class ActiveInitiationCommand : Command, ICommand
{
    private ActiveInitiationCommandDef Params;

    public ActiveInitiationCommand(ActiveInitiationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // AUDIT FIX: this used to send AbilityActivated immediately, i.e. before the cooldown/energy/state
        // requirements that follow it in the chain had been evaluated, so the client was told every press
        // succeeded. The confirmation is now sent when the activation commits (InstantActivation / Staged /
        // Timed activation) and CombatController answers AbilityFailed when the chain fails before that.
        result.SetPass();
    }
}

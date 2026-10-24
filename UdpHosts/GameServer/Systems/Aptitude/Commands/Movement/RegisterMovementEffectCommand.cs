using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Movement;

/// <summary>
/// AUDIT: implemented as pass. Registers "apply status effect X while in movement state Y" (sprint, jetpack,
/// glide). 110 of the 117 SDB defs are OnClient-only (the client applies them); the 7 OnServer ones concern
/// movement states the server does not track yet.
/// </summary>
public class RegisterMovementEffectCommand : Command, ICommand
{
    private RegisterMovementEffectCommandDef Params;

    public RegisterMovementEffectCommand(RegisterMovementEffectCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

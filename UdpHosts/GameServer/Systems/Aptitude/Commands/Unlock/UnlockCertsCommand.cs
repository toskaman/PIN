using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

/// <summary>
/// AUDIT: grants the "certificate" unlocks reconstructed for this command (see UnlockCommandHelper / ReconstructedUnlocks).
/// </summary>
public class UnlockCertsCommand : Command, ICommand
{
    private UnlockCertsCommandDef Params;

    public UnlockCertsCommand(UnlockCertsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        UnlockCommandHelper.Execute(this, context, "certificate", ref result);
    }
}

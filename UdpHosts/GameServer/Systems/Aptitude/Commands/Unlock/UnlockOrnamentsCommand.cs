using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

/// <summary>
/// AUDIT: grants the "ornaments" unlocks reconstructed for this command (see UnlockCommandHelper / ReconstructedUnlocks).
/// </summary>
public class UnlockOrnamentsCommand : Command, ICommand
{
    private UnlockOrnamentsCommandDef Params;

    public UnlockOrnamentsCommand(UnlockOrnamentsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        UnlockCommandHelper.Execute(this, context, "ornaments", ref result);
    }
}

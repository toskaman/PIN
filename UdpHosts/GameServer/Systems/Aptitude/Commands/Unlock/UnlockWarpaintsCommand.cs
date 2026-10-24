using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

/// <summary>
/// AUDIT: grants the "warpaints" unlocks reconstructed for this command (see UnlockCommandHelper / ReconstructedUnlocks).
/// </summary>
public class UnlockWarpaintsCommand : Command, ICommand
{
    private UnlockWarpaintsCommandDef Params;

    public UnlockWarpaintsCommand(UnlockWarpaintsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        UnlockCommandHelper.Execute(this, context, "warpaints", ref result);
    }
}

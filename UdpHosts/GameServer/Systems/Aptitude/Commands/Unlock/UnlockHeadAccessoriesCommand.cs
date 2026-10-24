using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

/// <summary>
/// AUDIT: grants the "head_accessories" unlocks reconstructed for this command (see UnlockCommandHelper / ReconstructedUnlocks).
/// </summary>
public class UnlockHeadAccessoriesCommand : Command, ICommand
{
    private UnlockHeadAccessoriesCommandDef Params;

    public UnlockHeadAccessoriesCommand(UnlockHeadAccessoriesCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        UnlockCommandHelper.Execute(this, context, "head_accessories", ref result);
    }
}

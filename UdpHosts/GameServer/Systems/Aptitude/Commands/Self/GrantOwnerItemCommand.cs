using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude.Commands.Unlock;

namespace GameServer.Systems.Aptitude.Commands.Self;

/// <summary>
/// AUDIT: grants the "item" unlocks reconstructed for this command (see UnlockCommandHelper / ReconstructedUnlocks).
/// </summary>
public class GrantOwnerItemCommand : Command, ICommand
{
    private GrantOwnerItemCommandDef Params;

    public GrantOwnerItemCommand(GrantOwnerItemCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        UnlockCommandHelper.Execute(this, context, "item", ref result);
    }
}

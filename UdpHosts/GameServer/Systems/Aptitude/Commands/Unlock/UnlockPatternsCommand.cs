using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

/// <summary>
/// AUDIT: grants the "czi_patterns" unlocks reconstructed for this command (see UnlockCommandHelper / ReconstructedUnlocks).
/// </summary>
public class UnlockPatternsCommand : Command, ICommand
{
    private UnlockPatternsCommandDef Params;

    public UnlockPatternsCommand(UnlockPatternsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        UnlockCommandHelper.Execute(this, context, "czi_patterns", ref result);
    }
}

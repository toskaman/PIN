using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

/// <summary>
/// AUDIT: documented pass: temporarily applies a visual unlock (APPLY/REMOVE pair); the visual is client-side.
/// </summary>
public class ApplyUnlockCommand : Command, ICommand
{
    private ApplyUnlockCommandDef Params;

    public ApplyUnlockCommand(ApplyUnlockCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

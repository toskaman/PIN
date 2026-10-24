using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: documented pass: client-side visual variant of the manned turret.
/// </summary>
public class SetVisualInfoIndexCommand : Command, ICommand
{
    private SetVisualInfoIndexCommandDef Params;

    public SetVisualInfoIndexCommand(SetVisualInfoIndexCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

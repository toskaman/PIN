using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented (no server parameters). See DropAllCarryable; carrying is not simulated, so it passes.
/// </summary>
public class DropCarryableCommand : Command, ICommand
{
    private DropCarryableCommandDef Params;

    public DropCarryableCommand(DropCarryableCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

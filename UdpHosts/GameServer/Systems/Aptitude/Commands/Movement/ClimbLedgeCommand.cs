using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Movement;

/// <summary>
/// AUDIT: implemented as pass (ledge climbing is client-side movement).
/// </summary>
public class ClimbLedgeCommand : Command, ICommand
{
    private ClimbLedgeCommandDef Params;

    public ClimbLedgeCommand(ClimbLedgeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

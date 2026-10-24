using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Movement;

/// <summary>
/// AUDIT: implemented as pass (dash/slide of the caster; client-predicted movement, the client reports the result).
/// </summary>
public class MovementSlideCommand : Command, ICommand
{
    private MovementSlideCommandDef Params;

    public MovementSlideCommand(MovementSlideCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

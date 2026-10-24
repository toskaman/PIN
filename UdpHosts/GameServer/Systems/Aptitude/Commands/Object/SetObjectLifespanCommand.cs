using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Object;

/// <summary>
/// AUDIT: documented pass: sets the lifespan of the object that applied the effect; server-only parameter (duration) not published.
/// </summary>
public class SetObjectLifespanCommand : Command, ICommand
{
    private SetObjectLifespanCommandDef Params;

    public SetObjectLifespanCommand(SetObjectLifespanCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Duration;

/// <summary>
/// AUDIT: duration tied to the lifetime of the owning object: passes while Self exists (the effect ends when the entity despawns).
/// </summary>
public class LifespanDurationCommand : Command, ICommand
{
    private LifespanDurationCommandDef Params;

    public LifespanDurationCommand(LifespanDurationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self == null)
        {
            result.SetFail();
            return;
        }

        result.SetPass();
    }
}

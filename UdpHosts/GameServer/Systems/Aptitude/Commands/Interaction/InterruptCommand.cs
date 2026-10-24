using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Interaction;

/// <summary>
/// AUDIT: documented pass: interrupts the target's interaction/channel; PIN has no interruptible channel state for these deployable rewards.
/// </summary>
public class InterruptCommand : Command, ICommand
{
    private InterruptCommandDef Params;

    public InterruptCommand(InterruptCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

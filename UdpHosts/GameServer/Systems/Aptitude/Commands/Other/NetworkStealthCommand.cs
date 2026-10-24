using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: documented pass: network relevance filtering (stealth) is not simulated; the client-side stealth visuals/stat modifiers of the same chain still apply.
/// </summary>
public class NetworkStealthCommand : Command, ICommand
{
    private NetworkStealthCommandDef Params;

    public NetworkStealthCommand(NetworkStealthCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

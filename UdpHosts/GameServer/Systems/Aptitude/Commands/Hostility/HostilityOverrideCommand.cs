using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Hostility;

/// <summary>
/// AUDIT: documented pass: developer polymorph consumables (faction override) - not player content.
/// </summary>
public class HostilityOverrideCommand : Command, ICommand
{
    private HostilityOverrideCommandDef Params;

    public HostilityOverrideCommand(HostilityOverrideCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

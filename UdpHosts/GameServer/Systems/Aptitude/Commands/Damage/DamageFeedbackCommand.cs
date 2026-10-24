using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Damage;

/// <summary>
/// AUDIT: documented pass: client hit feedback only.
/// </summary>
public class DamageFeedbackCommand : Command, ICommand
{
    private DamageFeedbackCommandDef Params;

    public DamageFeedbackCommand(DamageFeedbackCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

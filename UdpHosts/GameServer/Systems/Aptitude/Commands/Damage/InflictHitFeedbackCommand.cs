using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Damage;

/// <summary>
/// AUDIT: documented pass: client hit feedback (camera/animation) only.
/// </summary>
public class InflictHitFeedbackCommand : Command, ICommand
{
    private InflictHitFeedbackCommandDef Params;

    public InflictHitFeedbackCommand(InflictHitFeedbackCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

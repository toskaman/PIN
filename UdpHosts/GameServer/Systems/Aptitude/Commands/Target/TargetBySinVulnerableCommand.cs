using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT: documented pass: no SIN-vulnerability state beyond SinAcquire; keeps the current targets.
/// </summary>
public class TargetBySinVulnerableCommand : Command, ICommand
{
    private TargetBySinVulnerableCommandDef Params;

    public TargetBySinVulnerableCommand(TargetBySinVulnerableCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Duration;

/// <summary>
/// AUDIT: implemented as pass (aim-range/slope gate evaluated by the caster's client).
/// </summary>
public class AimRangeDurationCommand : Command, ICommand
{
    private AimRangeDurationCommandDef Params;

    public AimRangeDurationCommand(AimRangeDurationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}

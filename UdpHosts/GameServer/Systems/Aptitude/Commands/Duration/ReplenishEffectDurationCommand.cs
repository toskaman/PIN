using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Duration;

/// <summary>
/// AUDIT: implemented (no server parameters). Marks the next effect application of this chain as a replenish: an
/// existing instance on the target is refreshed instead of stacking / re-running its apply chain.
/// </summary>
public class ReplenishEffectDurationCommand : Command, ICommand
{
    private ReplenishEffectDurationCommandDef Params;

    public ReplenishEffectDurationCommand(ReplenishEffectDurationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        context.ReplenishNextEffect = true;
        result.SetPass();
    }
}

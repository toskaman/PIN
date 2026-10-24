using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Compares a stat of Self (optionally as a percentage of a second stat, e.g. Health/MaxHealth)
/// with Value. Most defs are "health below X%" / "shields above 0" gates of passives and NPC phase trackers.
/// </summary>
public class StatRequirementCommand : Command, ICommand
{
    private StatRequirementCommandDef Params;

    public StatRequirementCommand(StatRequirementCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Self;
        if (target == null)
        {
            result.SetFail();
            return;
        }

        float value = AptitudeStatReader.Get(target, (AptitudeStat)Params.Stat1);
        if (Params.Stat2 != 0)
        {
            float denom = AptitudeStatReader.Get(target, (AptitudeStat)Params.Stat2);
            value = denom > 0f ? value / denom * 100f : 0f;
        }

        float threshold = AbilitySystem.RegistryOp(context.Register, Params.Value, (Operand)Params.ValueRegop);
        bool pass = (Params.Lessthan != 0 && value < threshold)
                 || (Params.Greaterthan != 0 && value > threshold)
                 || (Params.Equalto != 0 && System.Math.Abs(value - threshold) < 0.0001f);

        if (pass)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}

using System.Linq;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Duration;

/// <summary>
/// AUDIT: implemented (server def has no parameters; semantics inferred from all 461 SDB chains). Used in an effect's
/// DURATION chain: the effect lives as long as it keeps being replenished (re-applied, typically by an aura owner's
/// UPDATE chain through ReplenishEffectDuration + ImpactApplyEffect). The window is the register when a chain loads
/// one (item-stat durations, small values are seconds), otherwise 1.5x the observed replenish interval (min 3 s,
/// 6 s before the second replenish).
/// AUDIT pass 9: the register counts only when this DURATION chain loads it before this command. Effect 5487 (Health
/// Surge heal over time) has a bare ReplenishableDuration and its UPDATE chain leaves "1.5 % of max health" in the
/// register, which ended the effect at once; the retail capture shows it living 9347–9559 ms (10 of 10) when it is not
/// replenished, and 12231 (also bare) 10680 ms, so an effect never replenished gets a 10 s window.
/// </summary>
public class ReplenishableDurationCommand : Command, ICommand
{
    private ReplenishableDurationCommandDef Params;

    public ReplenishableDurationCommand(ReplenishableDurationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var state = context.EffectState;
        if (state == null)
        {
            // Not running as part of an effect: nothing to expire.
            result.SetPass();
            return;
        }

        uint window;
        float reg = context.Register;
        if (!float.IsNaN(reg) && reg > 0f && LoadsRegisterBefore(state))
        {
            window = reg < 100f ? (uint)(reg * 1000f) : (uint)reg;
        }
        else if (state.ReplenishInterval > 0)
        {
            window = System.Math.Max(3000u, state.ReplenishInterval * 3 / 2);
        }
        else
        {
            window = 10000u;
        }

        uint now = context.Shard.CurrentTime;
        bool ok = now - state.LastReplenishTime < window;
        if (ok)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }

    private bool? _loadsRegister;

    /// <summary>Whether a register-loading command precedes this one in the effect's DURATION chain.</summary>
    private bool LoadsRegisterBefore(EffectState state)
    {
        if (_loadsRegister is { } cached)
        {
            return cached;
        }

        var cmds = state.Effect?.DurationChain?.Commands;
        int idx = cmds?.IndexOf(this) ?? -1;
        bool loads = idx < 0
            || cmds!.Take(idx).Any(c => c.GetType().Name.StartsWith("LoadRegister", System.StringComparison.Ordinal) || c.GetType().Name is "SetRegisterCommand" or "PopRegisterCommand" or "PeekRegisterCommand");
        _loadsRegister = loads;
        return loads;
    }
}

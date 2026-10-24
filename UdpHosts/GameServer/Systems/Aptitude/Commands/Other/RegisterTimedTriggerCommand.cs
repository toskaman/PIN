using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: partial reconstruction. The retail parameters of this server-only command were never released
/// (aptgss_RegisterTimedTriggerCommandDef.json only carries ids), so the timer length and the fired chain are unknown.
/// What the chain context does tell us: in 1.7 it is used as the only lifetime of status effects that have no
/// DURATION chain (e.g. effect 8248, the "recently snared" immunity applied by Crater / Cryo Grenade / Cryo Bolt).
/// Without it those effects would never expire (permanent snare immunity). So when executed from the APPLY chain of
/// an effect without a DURATION chain, the effect is scheduled to expire after <see cref="DefaultLifetimeMs"/>
/// (approximation, not retail data). Everywhere else (cosmetic audio/heartbeat triggers) it is a pass.
/// </summary>
public class RegisterTimedTriggerCommand : Command, ICommand
{
    public const uint DefaultLifetimeMs = 3000;

    /// <summary>
    /// Crowd-control immunity effects: retail patch 1.0.1791 notes "Being stunned by a player initiated stun effect
    /// prevents other player initiated stun effects from affecting the targeted player for 10 seconds."
    /// Effect 8248 is the equivalent immunity applied when the Crater/Cryo snare (4157) ends.
    /// </summary>
    public const uint CrowdControlImmunityMs = 10000;
    public static readonly System.Collections.Generic.HashSet<uint> CrowdControlImmunityEffects = [8248];

    private RegisterTimedTriggerCommandDef Params;

    public RegisterTimedTriggerCommand(RegisterTimedTriggerCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.ExecutionHint == ExecutionHint.ApplyEffect
            && context.EffectState is { } state
            && state.Effect?.DurationChain == null
            && context.Shard != null)
        {
            uint lifetime = CrowdControlImmunityEffects.Contains(state.Effect.Id) ? CrowdControlImmunityMs : DefaultLifetimeMs;
            state.ExpireAt = context.Shard.CurrentTimeLong + lifetime;
        }

        result.SetPass();
    }
}

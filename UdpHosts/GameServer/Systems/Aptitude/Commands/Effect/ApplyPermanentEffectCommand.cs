using System;
using GameServer.Enums;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Effect;

public class ApplyPermanentEffectCommand : Command, ICommand
{
    private readonly ApplyPermanentEffectCommandDef Params;

    public ApplyPermanentEffectCommand(ApplyPermanentEffectCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // AUDIT pass 6: boost consumables grant an account status effect (statusfx unlock with an expiry, as the retail
        // daily-reward boosts in the 2016 capture) reconstructed from the item name (research/audit/BOOSTS.md). This
        // takes precedence over the community effect_id 3509, which is only the "boost received" feedback effect the
        // chain applies right after.
        var boost = StaticDB.BoostParams.Get(Params?.Id ?? 0);
        if (boost != null && boost.EffectId != 0)
        {
            if (boost.ApplyEffect)
            {
                context.Abilities.DoApplyEffect(boost.EffectId, context.Self, new Context(context.Shard, context.Initiator ?? context.Self)
                {
                    ExecutionId = context.ExecutionId,
                    InitTime = context.InitTime,
                    ExecutionHint = ExecutionHint.ApplyEffect,
                });
            }
            else if (context.Self is Entities.Character.CharacterEntity character)
            {
                uint expires = boost.Permanent || boost.DurationSeconds == 0 ? 0 : (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + boost.DurationSeconds;
                character.GrantUnlocks("statusfx", [boost.EffectId], expires);
            }

            result.SetPass();
            return;
        }

        var effectId = Params?.EffectId ?? 0;
        if (effectId == 0)
        {
            Logger.Debug("ApplyPermanentEffectCommand: Boost item {Id} has no resolved EffectId, applying fallback stub.", Params?.Id);
            result.SetPass();
            return;
        }

        var effectContext = new Context(context.Shard, context.Initiator)
        {
            ExecutionId = context.ExecutionId,
            InitTime = context.InitTime,
            ExecutionHint = ExecutionHint.ApplyEffect,
        };

        if (context.Targets.Count > 0)
        {
            foreach (var target in context.Targets)
            {
                context.Abilities.DoApplyEffect(effectId, target, effectContext);
            }
        }
        else
        {
            context.Abilities.DoApplyEffect(effectId, context.Self, effectContext);
        }

        result.SetPass();
    }
}
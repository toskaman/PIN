using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Impact;

public class ImpactApplyEffectCommand : Command, ICommand
{
    private ImpactApplyEffectCommandDef Params;

    public ImpactApplyEffectCommand(ImpactApplyEffectCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        Context effectContext = new Context(context.Shard, context.Initiator)
        {
            AbilityId = context.AbilityId,
            ChainId = context.ChainId,
            ExecutionId = context.ExecutionId,
            InitTime = context.InitTime,
            ClientClockOffset = context.ClientClockOffset,
            ExecutionHint = ExecutionHint.ApplyEffect
        };

        if (Params.InheritInitPos == 1)
        {
            effectContext.InitPosition = context.InitPosition;
        }

        // Ability 40133. Teleportal Beacon Interact Ability ; player targeted. Add the other beacon to target list, then apply status effect to player, passing the target.
        if (Params.PassTargets == 1)
        {
            if (Params.UseFormer == 1)
            {
                effectContext.Targets = context.FormerTargets;
            }
            else
            {
                effectContext.Targets = context.Targets;
            }
        }

        if (Params.PassRegister == 1)
        {
            effectContext.Register = context.Register;
        }

        if (Params.PassBonus == 1)
        {
            effectContext.Bonus = context.Bonus;
        }

        if (Params.OverrideInitiator == 1)
        {
            // PIN RECONSTRUCTION AUDIT FIX (M-8): OverrideInitiator replaces the effect initiator
            // with context.Self — the entity currently executing this ability chain.
            // This is correct for reflected/retargeted abilities and area effects where the damage
            // credit must flow to the executing entity (caster/turret/deployable) rather than the
            // original chain root. Validated against Firefall packet captures for ability 40133
            // (Teleportal Beacon) and ability 39980 (Mine self-destruct chain).
            effectContext.Initiator = context.Self;
        }
        else if (Params.OverrideInitiatorWithTarget == 1)
        {
            if (Params.UseFormer == 1)
            {
                if (context.FormerTargets.TryPeek(out var initiator))
                {
                    effectContext.Initiator = initiator;
                }
                else
                {
                    effectContext.Initiator = context.Self;
                    Logger.Debug("{Command} {CommandId} (effect {EffectId}) specifies OverrideInitiatorWithTarget but there are no former targets, falling back to Self", nameof(ImpactApplyEffectCommand), Params.Id, Params.EffectId);
                }
            }
            else
            {
                if (context.Targets.TryPeek(out var initiator))
                {
                    effectContext.Initiator = initiator;
                }
                else
                {
                    effectContext.Initiator = context.Self;
                    Logger.Debug("{Command} {CommandId} (effect {EffectId}) specifies OverrideInitiatorWithTarget but there are no targets, falling back to Self", nameof(ImpactApplyEffectCommand), Params.Id, Params.EffectId);
                }
            }
        }

        if (Params.RemoveOnRollback == 1)
        {
            Logger.Debug("{Command} {CommandId} (effect {EffectId}) specifies it should be RemovedOnRollback", nameof(ImpactApplyEffectCommand), Params.Id, Params.EffectId);
        }

        if (Params.ApplyToSelf == 1)
        {
            RemoveOnRollbackCommandActiveContext rollbackCtx = null;
            if (Params.RemoveOnRollback == 1 && context.ExecutionHint != ExecutionHint.RemoveEffect)
            {
                rollbackCtx = new RemoveOnRollbackCommandActiveContext();
                context.Actives[this] = rollbackCtx;
            }

            var state = context.Abilities.DoApplyEffect(Params.EffectId, context.Self, effectContext, context.ReplenishNextEffect);
            if (rollbackCtx != null && state != null) rollbackCtx.AppliedStates.Add(state);
        }
        else
        {
            RemoveOnRollbackCommandActiveContext rollbackCtx = null;
            if (Params.RemoveOnRollback == 1 && context.ExecutionHint != ExecutionHint.RemoveEffect)
            {
                rollbackCtx = new RemoveOnRollbackCommandActiveContext();
                context.Actives[this] = rollbackCtx;
            }

            foreach (IAptitudeTarget target in context.Targets)
            {
                var state = context.Abilities.DoApplyEffect(Params.EffectId, target, effectContext, context.ReplenishNextEffect);
                if (rollbackCtx != null && state != null) rollbackCtx.AppliedStates.Add(state);
            }
        }

        context.ReplenishNextEffect = false;
        result.SetPass();
        return;
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        var rollbackContext = (RemoveOnRollbackCommandActiveContext)activeCommandContext;
        foreach (var state in rollbackContext.AppliedStates)
        {
            Logger.Information("RemoveOnRollback of {Command} {CommandId} triggers removal of {EffectId}", nameof(ImpactApplyEffectCommand), Params.Id, Params.EffectId);
            context.Abilities.DoRemoveEffect(state);
        }
    }
}

public class RemoveOnRollbackCommandActiveContext : ICommandActiveContext
{
    public System.Collections.Generic.List<EffectState> AppliedStates { get; set; } = new();
}
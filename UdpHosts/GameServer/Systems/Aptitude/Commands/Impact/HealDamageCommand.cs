using System;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Vehicle;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Impact;

public class HealDamageCommand : Command, ICommand
{
    private readonly HealDamageCommandDef Params;

    public HealDamageCommand(HealDamageCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float heal = AbilitySystem.RegistryOp(context.Register, Params.Healpoints, (Operand)Params.HealpointsRegop);
        int healAmount = Math.Max(0, (int)MathF.Round(heal));
        if (healAmount <= 0 && Params.Healpoints > 0)
        {
            healAmount = Params.Healpoints;
        }

        if (healAmount <= 0)
        {
            result.SetPass();
            return;
        }

        var targets = context.Targets.Count > 0 ? context.Targets : (context.Self != null ? new AptitudeTargets(context.Self) : new AptitudeTargets());

        // AUDIT FIX: heal through DamageSystem.ApplyHeal (HealingReceived modifiers, heal events for XP/assist
        // bookkeeping) instead of poking health directly; dead characters are not healed back to life by heal-over-time.
        foreach (var target in targets)
        {
            if (target is CharacterEntity { IsDeadOrIncapacitated: true })
            {
                continue;
            }

            int amount = healAmount;
            if (context.Initiator is CharacterEntity healer)
            {
                // AUDIT: gear "Bonus Healing Dealt" / "Bonus Repairing Dealt" registered by the core passive.
                float bonus = healer.GetDamageBonus(target is CharacterEntity ? "healing" : "repair");
                if (bonus != 0f)
                {
                    amount = Math.Max(0, (int)MathF.Round(amount * (1f + bonus)));
                }
            }

            if (target is IEntity entity && context.Shard.Damage != null)
            {
                context.Shard.Damage.ApplyHeal(entity, amount, context.Initiator as IEntity);
            }
            else if (target is CharacterEntity character)
            {
                character.SetCurrentHealth(character.CurrentHealth + healAmount);
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
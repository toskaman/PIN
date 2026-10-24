using System;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Damage;

public class InflictDamageCommand : Command, ICommand
{
    private readonly InflictDamageCommandDef Params;

    public InflictDamageCommand(InflictDamageCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float damage = AbilitySystem.RegistryOp(context.Register, Params.Damagepoints, (Operand)Params.DamagepointsRegop);

        // AUDIT FIX: Weapondamage=1 means "Damagepoints percent of the weapon damage" (SetWeaponDamage value when the
        // chain set one, otherwise the damage per round of the caster's active weapon).
        if (Params.Weapondamage == 1)
        {
            float weaponDamage = context.WeaponDamage ?? ((context.Initiator as CharacterEntity)?.GetActiveWeaponDetails()?.Weapon?.DamagePerRound ?? 0f);
            damage = weaponDamage * (Params.Damagepoints != 0 ? Params.Damagepoints / 100f : 1f);
        }

        int damageAmount = Math.Max(0, (int)MathF.Round(damage));

        if (damageAmount <= 0 && Params.Damagepoints > 0 && Params.Weapondamage != 1)
        {
            damageAmount = Params.Damagepoints;
        }

        // AUDIT: gear "Bonus Ability Damage" registered by the core passive.
        if (damageAmount > 0 && context.Initiator is CharacterEntity dealer)
        {
            float bonus = dealer.GetDamageBonus("ability");
            if (bonus != 0f)
            {
                damageAmount = Math.Max(0, (int)MathF.Round(damageAmount * (1f + bonus)));
            }
        }

        if (damageAmount <= 0)
        {
            result.SetPass();
            return;
        }

        var sourceEntity = context.Initiator as IEntity;

        foreach (var target in context.Targets)
        {
            if (target is IEntity targetEntity)
            {
                int effectiveDamage = damageAmount;
                if (targetEntity is CharacterEntity targetChar)
                {
                    byte respId = targetChar.GetDamageResponseId();
                    float mult = SDBInterface.GetDamageMitigationMultiplier(respId, Params.DamageType);
                    if (mult > 0f && Math.Abs(mult - 1.0f) > 0.001f)
                    {
                        effectiveDamage = Math.Max(1, (int)MathF.Round(effectiveDamage * mult));
                    }
                }

                context.Shard.Damage.ApplyDamage(targetEntity, effectiveDamage, sourceEntity, DamageKind.Ability, false);

                // AUDIT FIX: Splashrange (5 on almost every one of the 2450 SDB defs) is the hit-effect radius, not a
                // second damage query: the targets were already chosen by the chain's targeting commands. Dealing the
                // damage again to every entity within that radius double-hit enemies and damaged allies and the caster.
            }
        }

        result.SetPass();
    }
}
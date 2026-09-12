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
        int damageAmount = Math.Max(0, (int)MathF.Round(damage));

        if (damageAmount <= 0 && Params.Damagepoints > 0)
        {
            damageAmount = Params.Damagepoints;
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

                context.Shard.Damage.ApplyDamage(targetEntity, effectiveDamage, sourceEntity);

                float splashRange = AbilitySystem.RegistryOp(context.Register, Params.Splashrange, (Operand)Params.SplashrangeRegop);
                if (splashRange > 0f && context.Shard.Physics != null)
                {
                    var nearbyEntityIds = context.Shard.Physics.QueryEntityIdsInSphere(
                        targetEntity.Position,
                        splashRange,
                        sourceEntity?.EntityId ?? 0);

                    foreach (var nearbyId in nearbyEntityIds)
                    {
                        if (nearbyId != targetEntity.EntityId && context.Shard.Entities.TryGetValue(nearbyId, out var splashTarget))
                        {
                            context.Shard.Damage.ApplyDamage(splashTarget, effectiveDamage, sourceEntity);
                        }
                    }
                }
            }
        }

        result.SetPass();
    }
}
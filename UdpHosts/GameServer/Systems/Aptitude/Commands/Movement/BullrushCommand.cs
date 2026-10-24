using System;
using System.Linq;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Movement;

public class BullrushCommand : Command, ICommand
{
    private readonly BullrushCommandDef Params;

    public BullrushCommand(BullrushCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is null)
        {
            result.SetFail();
            return;
        }

        float speed = AbilitySystem.RegistryOp(context.Register, Params.Speed, (Operand)Params.SpeedRegop);
        if (speed <= 0f && Params.Speed > 0f)
        {
            speed = Params.Speed;
        }

        if (speed <= 0f)
        {
            speed = 15f;
        }

        float durationMs = AbilitySystem.RegistryOp(context.Register, Params.Duration, (Operand)Params.DurationRegop);
        if (durationMs <= 0f && Params.Duration > 0f)
        {
            durationMs = Params.Duration;
        }

        if (durationMs <= 0f)
        {
            durationMs = 1000f;
        }

        float rushDistance = Math.Max(5f, speed * (durationMs / 1000f));
        Vector3 origin = context.Self.Position;
        Vector3 forward = context.Self is CharacterEntity charEntity ? charEntity.AimDirection : Vector3.UnitX;
        forward.Z = 0;
        if (forward.LengthSquared() > 0.001f)
        {
            forward = Vector3.Normalize(forward);
        }
        else
        {
            forward = Vector3.UnitX;
        }

        const float chargeRadius = 3.5f;

        var hitEntities = context.Shard.Entities.Values
            .OfType<BaseAptitudeEntity>()
            .Where(entity =>
            {
                if (entity == context.Self)
                {
                    return false;
                }

                Vector3 toTarget = entity.Position - origin;
                float proj = Vector3.Dot(toTarget, forward);
                if (proj < -1f || proj > rushDistance + 1f)
                {
                    return false;
                }

                Vector3 perp = toTarget - (proj * forward);
                perp.Z = 0;
                return perp.Length() <= chargeRadius;
            })
            .ToList();

        foreach (var target in hitEntities)
        {
            context.Targets.Push(target);

            if (Params.ImpactEffect > 0)
            {
                context.Shard.Abilities.DoApplyEffect(Params.ImpactEffect, target, context);
            }
            else
            {
                int damageAmount = Math.Max(50, (int)(speed * 10f));
                if (context.Self is IEntity attacker)
                {
                    context.Shard.Damage.ApplyDamage(target, damageAmount, attacker);
                }
            }
        }

        Logger.Information(
            "{Command} {CommandId} executed: speed={Speed}, duration={Duration}ms, distance={Dist:F1}m, hits={Hits}",
            nameof(BullrushCommand),
            Params.Id,
            speed,
            durationMs,
            rushDistance,
            hitEntities.Count);

        result.SetPass();
    }
}
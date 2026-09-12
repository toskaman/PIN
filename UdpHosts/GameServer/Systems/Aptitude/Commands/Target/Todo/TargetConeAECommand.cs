using System;
using System.Linq;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetConeAECommand : Command, ICommand
{
    private readonly TargetConeAECommandDef Params;

    public TargetConeAECommand(TargetConeAECommandDef par)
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

        context.FormerTargets = new AptitudeTargets(context.Targets);

        float range = AbilitySystem.RegistryOp(context.Register, Params.Range, (Operand)Params.RangeRegop);
        if (range <= 0f && Params.Range > 0f)
        {
            range = Params.Range;
        }

        if (range <= 0f)
        {
            range = 15f;
        }

        Vector3 origin = context.Self.Position;
        Vector3 forward = context.Self is CharacterEntity charEntity ? charEntity.AimDirection : Vector3.UnitX;
        if (forward.LengthSquared() > 0.001f)
        {
            forward = Vector3.Normalize(forward);
        }
        else
        {
            forward = Vector3.UnitX;
        }

        float angleRad = Params.Angle;
        if (angleRad > MathF.PI)
        {
            angleRad = angleRad * MathF.PI / 180f;
        }

        if (angleRad <= 0f)
        {
            angleRad = MathF.PI / 3f;
        }

        float halfAngleCos = MathF.Cos(angleRad / 2f);

        var matches = context.Shard.Entities.Values
            .OfType<BaseAptitudeEntity>()
            .Where(candidate =>
            {
                if (candidate == context.Self)
                {
                    return false;
                }

                Vector3 diff = candidate.Position - origin;
                float dist = diff.Length();
                if (dist > range || (Params.MinRadius > 0 && dist < Params.MinRadius))
                {
                    return false;
                }

                if (dist < 0.001f)
                {
                    return true;
                }

                Vector3 dir = diff / dist;
                return Vector3.Dot(forward, dir) >= halfAngleCos;
            })
            .ToList();

        if (Params.SortByAngle != 0)
        {
            matches = matches
                .OrderByDescending(candidate =>
                {
                    Vector3 diff = candidate.Position - origin;
                    float dist = diff.Length();
                    return dist > 0.001f ? Vector3.Dot(forward, diff / dist) : 1f;
                })
                .ToList();
        }

        byte maxTargets = Params.MaxTargets > 0 ? Params.MaxTargets : byte.MaxValue;
        foreach (var match in matches)
        {
            if (context.Targets.Count >= maxTargets)
            {
                break;
            }

            context.Targets.Push(match);
        }

        if (context.Targets.Count < Params.MinTargets)
        {
            result.SetFail();
            return;
        }

        Logger.Information(
            "{Command} {CommandId} executed: range={Range:F1}m, angle={Angle:F1}rad, found={Count}, totalTargets={Targets}",
            nameof(TargetConeAECommand),
            Params.Id,
            range,
            angleRad,
            matches.Count,
            context.Targets.Count);

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
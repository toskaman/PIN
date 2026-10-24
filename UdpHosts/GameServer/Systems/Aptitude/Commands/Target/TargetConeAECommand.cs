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

        if (context.FormerTargets.Count == 0)
        {
            context.FormerTargets = new AptitudeTargets(context.Targets);
        }

        float range = AbilitySystem.RegistryOp(context.Register, Params.Range, (Operand)Params.RangeRegop);
        if (range <= 0f && Params.Range > 0f)
        {
            range = Params.Range;
        }

        if (range <= 0f)
        {
            range = 15f;
        }

        // AUDIT FIX: honour UseInitPos like TargetPBAE (cone originating at the initiation position).
        Vector3 origin = Params.UseInitPos == 1 ? context.InitPosition : context.Self.Position;
        Vector3 forward = Vector3.UnitY;
        Vector3 bodyForward = Vector3.UnitY;
        if (context.Self is CharacterEntity charEntity)
        {
            if (charEntity.Orientation != Quaternion.Identity)
            {
                var bf = Vector3.Transform(Vector3.UnitY, charEntity.Orientation);
                if (bf.LengthSquared() > 0.001f)
                {
                    bodyForward = Vector3.Normalize(bf);
                }
            }

            if (Params.UseBodyOrient == 1)
            {
                forward = bodyForward;
            }
            else if (charEntity.AimDirection.LengthSquared() > 0.001f)
            {
                forward = Vector3.Normalize(charEntity.AimDirection);
            }
            else
            {
                forward = bodyForward;
            }
        }
        else
        {
            forward = Vector3.UnitX;
            bodyForward = Vector3.UnitX;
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

        var activeInteractionTarget = (context.Self as CharacterEntity)?.InteractionTarget;
        var matches = context.Shard.Entities.Values
            .OfType<BaseAptitudeEntity>()
            .Where(candidate =>
            {
                if (candidate == context.Self)
                {
                    return false;
                }

                bool isInteractingWithCandidate = candidate == activeInteractionTarget;
                float effectiveRange = range;
                if (Params.IncludeInteractives == 1 || isInteractingWithCandidate)
                {
                    if (candidate is BaseEntity baseEnt && baseEnt.Interaction != null)
                    {
                        effectiveRange = MathF.Max(range, baseEnt.Interaction.Radius);
                    }

                    if (isInteractingWithCandidate)
                    {
                        effectiveRange += 1.0f;
                    }
                }

                Vector3 diff = candidate.Position - origin;
                float hDist = MathF.Sqrt(diff.X * diff.X + diff.Y * diff.Y);
                float vDist = MathF.Abs(diff.Z);
                float maxHeight = (candidate is BaseEntity be && be.Interaction?.Height > 0) ? be.Interaction.Height + 1.5f : 3.5f;

                if (hDist > effectiveRange || (Params.MinRadius > 0 && hDist < Params.MinRadius))
                {
                    return false;
                }

                if (vDist > maxHeight && !isInteractingWithCandidate)
                {
                    return false;
                }

                if (hDist < 0.001f)
                {
                    return true;
                }

                Vector2 forward2D = forward.X != 0 || forward.Y != 0 ? Vector2.Normalize(new Vector2(forward.X, forward.Y)) : Vector2.UnitY;
                Vector2 body2D = bodyForward.X != 0 || bodyForward.Y != 0 ? Vector2.Normalize(new Vector2(bodyForward.X, bodyForward.Y)) : Vector2.UnitY;
                Vector2 dir2D = new Vector2(diff.X / hDist, diff.Y / hDist);

                float dot = Vector2.Dot(forward2D, dir2D);
                float bodyDot = Vector2.Dot(body2D, dir2D);

                return dot >= halfAngleCos || bodyDot >= halfAngleCos;
            })
            .ToList();

        if (Params.SortByAngle != 0)
        {
            matches = matches
                .OrderByDescending(candidate =>
                {
                    Vector3 diff = candidate.Position - origin;
                    float hDist = MathF.Sqrt(diff.X * diff.X + diff.Y * diff.Y);
                    if (hDist <= 0.001f) return 1f;
                    Vector2 forward2D = forward.X != 0 || forward.Y != 0 ? Vector2.Normalize(new Vector2(forward.X, forward.Y)) : Vector2.UnitY;
                    Vector2 dir2D = new Vector2(diff.X / hDist, diff.Y / hDist);
                    return Vector2.Dot(forward2D, dir2D);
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
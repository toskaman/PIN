using System;
using System.Linq;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetPBAECommand : Command, ICommand
{
    private TargetPBAECommandDef Params;

    public TargetPBAECommand(TargetPBAECommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.FormerTargets.Count == 0)
        {
            context.FormerTargets = new AptitudeTargets(context.Targets);
        }

        // Unused:
        // Params.IgnoreWalls
        // Params.ScaleOffset
        // Params.ScaleQuerySize
        // Params.AimPosOffset
        // Params.UseInitPos
        // Params.UseBodyPosition
        if (Params.MaxTargets > 0 && context.Targets.Count >= Params.MaxTargets)
        {
            Logger.Warning("The context target count {contextTargetCount} exceeds the MaxTargets {paramMaxTargets} BEFORE command executes", context.Targets.Count, Params.MaxTargets);
        }

        float radius = AbilitySystem.RegistryOp(context.Register, Params.Radius, (Operand)Params.RadiusRegop);
        if (Params.UseWeaponRadius == 1)
        {
            Logger.Debug("{Command} {CommandId} has UseWeaponRadius set to 1, investigate what to do", nameof(TargetPBAECommand), Params.Id);
        }

        if (Params.Filter == 1)
        {
            // 2202 commands have value 0, 5 commands have value 1
            // Probably remove from context.Targets all targets selected using other Params
            Logger.Debug("{Command} {CommandId} has Filter set to 1, investigate what to do", nameof(TargetPBAECommand), Params.Id);
        }

        // It seems that all 4 combos of UseInitPos and UseBodyPosition are possible (e.g. they can both be 0, both be 1 or be exclusive)
        // No idea what that implies...
        // AUDIT FIX: UseInitPos centres the query on the initiation position (projectile impact point, deployable
        // spot, ...). It used to always be the caster's position, so every impact AoE hit around the shooter.
        Vector3 origin = Params.UseInitPos == 1 ? context.InitPosition : context.Self.Position;
        var activeInteractionTarget = (context.Self as CharacterEntity)?.InteractionTarget;

        var matches = context.Shard.Entities
        .Where((pair) =>
        {
            if (pair.Value is BaseAptitudeEntity compatibleEntity)
            {
                if (Params.IncludeSelf == 0 && compatibleEntity == context.Self)
                {
                    // If IncludeSelf is 0, we shall not target self. Otherwise, it's a valid target, and based on our origin it'll almost certainly be included.
                    return false;
                }

                bool isInteractingWithCandidate = compatibleEntity == activeInteractionTarget;
                float effectiveRadius = radius;
                if (Params.IncludeInteractives == 1 || isInteractingWithCandidate)
                {
                    if (compatibleEntity is BaseEntity baseEnt && baseEnt.Interaction != null)
                    {
                        effectiveRadius = MathF.Max(radius, baseEnt.Interaction.Radius);
                    }

                    if (isInteractingWithCandidate)
                    {
                        effectiveRadius += 1.0f;
                    }
                }

                Vector3 diff = compatibleEntity.Position - origin;
                float hDist = MathF.Sqrt(diff.X * diff.X + diff.Y * diff.Y);
                float vDist = MathF.Abs(diff.Z);
                float maxHeight = (compatibleEntity is BaseEntity be && be.Interaction?.Height > 0) ? be.Interaction.Height + 1.5f : 3.5f;

                if (hDist <= effectiveRadius && (vDist <= maxHeight || isInteractingWithCandidate))
                {
                    return true;
                }
            }

            return false;
        })
        .Select((pair) => pair.Value as BaseAptitudeEntity)
        // AUDIT: closest first, so that MaxTargets keeps the nearest entities; with tiny objects (fire patches, clouds)
        // now spawned, an arbitrary order could fill MaxTargets with them before the enemies next to the caster
        .OrderBy(e => Vector3.DistanceSquared(e.Position, origin))
        .ToList();

        int maxToTake = Params.MaxTargets > 0 ? Math.Max(0, Params.MaxTargets - context.Targets.Count) : matches.Count;
        foreach (var match in matches.Take(maxToTake))
        {
            context.Targets.Push(match);
        }

        // AUDIT: reaching MaxTargets is the normal cap (more tiny objects/NPCs in range than the ability hits), only a count
        // above it is unexpected
        if (Params.MaxTargets > 0 && context.Targets.Count > Params.MaxTargets)
        {
            Logger.Warning("The context target count {contextTargetCount} exceeds the MaxTargets {paramMaxTargets} AFTER command executes", context.Targets.Count, Params.MaxTargets);
        }

        if (context.Targets.Count < Params.MinTargets)
        {
            Logger.Debug("{Command} {CommandId} The context target count is below the MinTargets ({Min}) AFTER command executes, returning false", nameof(TargetPBAECommand), Params.Id, Params.MinTargets);
            result.SetFail();
            return;
        }

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}
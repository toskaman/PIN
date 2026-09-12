using System;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetSingleCommand : Command, ICommand
{
    private readonly TargetSingleCommandDef Params;

    public TargetSingleCommand(TargetSingleCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // 1. If context already has targets, trim to single primary target
        if (context.Targets.Count > 0)
        {
            var primary = context.Targets.Peek();
            context.FormerTargets = context.Targets;
            context.Targets = new AptitudeTargets(primary);
            result.SetPass();
            return;
        }

        // 2. Otherwise, find a target in initiator's aim line or forward view
        var initiator = (context.Initiator ?? context.Self) as CharacterEntity;
        if (initiator != null)
        {
            float range = Params.Range > 0 ? Params.Range : 75f;
            Vector3 origin = initiator.Position + new Vector3(0, 0, 1.5f);
            Vector3 aimDir = initiator.AimDirection;
            if (aimDir.LengthSquared() < 0.001f)
            {
                aimDir = Vector3.UnitX;
            }
            else
            {
                aimDir = Vector3.Normalize(aimDir);
            }

            // Raycast check via physics engine
            if (context.Shard.Physics != null)
            {
                var (hit, hitPos, hitEnt) = context.Shard.Physics.TargetRayCast(origin, aimDir, initiator, range);
                if (hit && hitEnt != 0 && context.Shard.Entities.TryGetValue(hitEnt, out var hitEntity) && hitEntity is IAptitudeTarget aptTarget)
                {
                    context.Targets.Push(aptTarget);
                    result.SetPass();
                    return;
                }
            }

            // Proximity cone fallback
            IAptitudeTarget bestTarget = null;
            float bestDist = float.MaxValue;
            foreach (var entity in context.Shard.Entities.Values)
            {
                if (entity == initiator || entity is not IAptitudeTarget candidate)
                {
                    continue;
                }

                Vector3 toTarget = entity.Position - initiator.Position;
                float dist = toTarget.Length();
                if (dist <= range && dist > 0.1f)
                {
                    Vector3 toDir = toTarget / dist;
                    float dot = Vector3.Dot(aimDir, toDir);
                    if (dot > 0.7f && dist < bestDist)
                    {
                        bestDist = dist;
                        bestTarget = candidate;
                    }
                }
            }

            if (bestTarget != null)
            {
                context.Targets.Push(bestTarget);
                result.SetPass();
                return;
            }
        }

        if (Params.StaticOnly == 0 && context.Targets.Count == 0)
        {
            result.SetFail();
            return;
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
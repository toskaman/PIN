using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Turret.Event;
using AeroMessages.GSS.Turret.View;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Turret;
using GameServer.StaticDB;
using GameServer.Systems.Combat;

namespace GameServer;

public partial class AIEngine
{
    private readonly ConcurrentDictionary<ulong, TurretBrain> _turretBrains = new();

    public void TickTurrets(float deltaSeconds, ulong currentTime, CancellationToken ct)
    {
        var deployables = _shard.Entities.Values.OfType<DeployableEntity>().ToArray();
        var liveTurretIds = new HashSet<ulong>();

        foreach (var deployable in deployables)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (deployable.Turret == null || deployable.CurrentHealth <= 0)
            {
                if (deployable.Turret?.Turret_ObserverView != null
                    && deployable.Turret.Turret_ObserverView.WeaponBurstFiredProp != deployable.Turret.Turret_ObserverView.WeaponBurstEndedProp)
                {
                    deployable.Turret.SetFireEnd(_shard.CurrentTime);
                    _shard.EntityMan.FlushChanges(deployable.Turret);
                }

                continue;
            }

            if (deployable.Turret.IsPlayerControlled)
            {
                continue;
            }

            liveTurretIds.Add(deployable.Turret.EntityId);
            TickAutonomousTurret(deployable, deltaSeconds, currentTime);
        }

        foreach (var staleId in _turretBrains.Keys.Where(id => !liveTurretIds.Contains(id)).ToArray())
        {
            _turretBrains.TryRemove(staleId, out _);
        }
    }

    private void TickAutonomousTurret(DeployableEntity deployable, float deltaSeconds, ulong currentTime)
    {
        var turret = deployable.Turret;
        var brain = _turretBrains.GetOrAdd(turret.EntityId, _ => new TurretBrain());

        float range = 50f;
        ulong cooldownMs = 400;
        int damage = 85;

        if (turret.Type == 12)
        {
            range = 60f;
            cooldownMs = 300;
            damage = 45;
        }
        else if (turret.Type is 19 or 20)
        {
            range = 55f;
            cooldownMs = 450;
            damage = 95;
        }

        uint turretFaction = turret.HostilityInfo.Flags.HasFlag(AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction)
            ? turret.HostilityInfo.FactionId
            : (deployable.HostilityInfo.Flags.HasFlag(AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction)
                ? deployable.HostilityInfo.FactionId
                : 1u);

        CharacterEntity target = null;
        if (brain.TargetEntityId != 0 && _shard.Entities.TryGetValue(brain.TargetEntityId, out var existing) && existing is CharacterEntity existingChar)
        {
            if (IsLiving(existingChar) && !IsAircraftOrVehicleOrProp(existingChar) && Vector3.Distance(deployable.Position, existingChar.Position) <= range)
            {
                target = existingChar;
            }
        }

        if (target == null)
        {
            brain.TargetEntityId = 0;
            float nearestDistSq = range * range;
            foreach (var entity in _shard.Entities.Values)
            {
                if (entity is not CharacterEntity candidate)
                {
                    continue;
                }

                if (candidate.IsPlayerControlled || !IsLiving(candidate) || IsAircraftOrVehicleOrProp(candidate))
                {
                    continue;
                }

                uint candidateFaction = GetNpcFactionId(candidate);
                bool isHostile = IsHostileTowardFaction(turretFaction, candidateFaction) || (turretFaction == 1 && IsHostileTowardPlayers(candidateFaction));

                if (!isHostile)
                {
                    continue;
                }

                float distSq = Vector3.DistanceSquared(deployable.Position, candidate.Position);
                if (distSq < nearestDistSq)
                {
                    nearestDistSq = distSq;
                    target = candidate;
                }
            }

            if (target != null)
            {
                brain.TargetEntityId = target.EntityId;
            }
        }

        if (target == null)
        {
            brain.TargetEntityId = 0;
            if (turret.Turret_ObserverView.WeaponBurstFiredProp != turret.Turret_ObserverView.WeaponBurstEndedProp)
            {
                turret.SetFireEnd(Math.Max(_shard.CurrentTime, turret.Turret_ObserverView.WeaponBurstFiredProp));
                _shard.EntityMan.FlushChanges(turret);
            }

            return;
        }

        var muzzlePos = deployable.Position + new Vector3(0, 0, 1.2f);
        var targetAimPos = target.Position + new Vector3(0, 0, 1.0f);
        var diff = targetAimPos - muzzlePos;
        if (diff.LengthSquared() < 0.001f)
        {
            return;
        }

        var aimDir = Vector3.Normalize(diff);
        var yaw = MathF.Atan2(aimDir.X, aimDir.Y);
        var horizontalDist = MathF.Sqrt((aimDir.X * aimDir.X) + (aimDir.Y * aimDir.Y));
        var pitch = MathF.Atan2(aimDir.Z, horizontalDist);

        var yawRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yaw);
        var pitchRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -pitch);
        var worldRot = yawRot * pitchRot;

        // Turret pose is local to parent deployable; tripod base remains stationary
        var targetLocalRot = Quaternion.Inverse(deployable.Orientation) * worldRot;

        // Smooth angular interpolation (turn rate limit: ~458 deg/s)
        Quaternion smoothRot;
        if (brain.CurrentRotation == Quaternion.Identity || brain.CurrentRotation.LengthSquared() < 0.001f)
        {
            smoothRot = targetLocalRot;
        }
        else
        {
            float maxTurnRate = 8.0f; // radians/sec
            float dt = Math.Clamp(deltaSeconds, 0.001f, 0.2f);
            float dot = Math.Clamp(Math.Abs(Quaternion.Dot(brain.CurrentRotation, targetLocalRot)), -1.0f, 1.0f);
            float angle = MathF.Acos(dot) * 2f;
            float maxAngle = maxTurnRate * dt;
            float t = angle > 0.0001f ? Math.Min(1.0f, maxAngle / angle) : 1.0f;
            smoothRot = Quaternion.Slerp(brain.CurrentRotation, targetLocalRot, t);
        }

        brain.CurrentRotation = smoothRot;

        turret.Turret_ObserverView.CurrentPoseProp = new CurrentPoseStruct
        {
            Rotation = smoothRot,
            ShortTime = _shard.CurrentShortTime
        };

        deployable.SetAimDirection(aimDir);
        deployable.SetAimPosition(targetAimPos);

        _shard.EntityMan.FlushChanges(turret);
        _shard.EntityMan.FlushChanges(deployable);

        if (currentTime >= brain.NextFireAt)
        {
            brain.NextFireAt = currentTime + cooldownMs;
            turret.SetFireBurst(_shard.CurrentTime);
            turret.SetFireEnd(_shard.CurrentTime + 100);
            _shard.EntityMan.FlushChanges(turret);

            var projFired = new AeroMessages.GSS.Turret.Event.WeaponProjectileFired
            {
                Time = _shard.CurrentTime,
                Aim = aimDir,
                HaveMoreData = 0
            };

            _shard.EntityMan.SendToScoped(turret, projFired);

            var sourceEntity = (IEntity)deployable.Owner ?? turret;
            _shard.Damage.ApplyDamage(target, damage, sourceEntity);
            _shard.EntityMan.FlushChanges(target);

            var feedback = new HitFeedback(_shard);
            feedback.TookDebugHit(target, sourceEntity, damage, false, false);
        }
    }

    private bool IsAircraftOrVehicleOrProp(CharacterEntity candidate)
    {
        if (candidate.AttachedToEntity != null)
        {
            return true;
        }

        if (candidate.TypeId != 0)
        {
            var monsterInfo = SDBInterface.GetMonster(candidate.TypeId);
            if (monsterInfo != null)
            {
                if (monsterInfo.CharinfoId != 0)
                {
                    var charInfo = SDBInterface.GetCharInfo(monsterInfo.CharinfoId);
                    if (charInfo?.Name != null)
                    {
                        var name = charInfo.Name;
                        if (name.Contains("ship", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("plane", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("trans", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("craft", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("flyer", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("dropship", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(monsterInfo.Behavior))
                {
                    if (monsterInfo.Behavior.Contains("dropship", StringComparison.OrdinalIgnoreCase)
                        || monsterInfo.Behavior.Contains("ship", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private sealed class TurretBrain
    {
        public ulong TargetEntityId { get; set; }
        public ulong NextFireAt { get; set; }
        public Quaternion CurrentRotation { get; set; } = Quaternion.Identity;
    }
}

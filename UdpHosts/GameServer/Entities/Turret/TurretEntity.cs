using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Turret.Command;
using AeroMessages.GSS.Turret.Controller;
using AeroMessages.GSS.Turret.View;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.Combat;

namespace GameServer.Entities.Turret;

public sealed class TurretEntity : BaseEntity
{
    private uint _traceId = 1;

    public TurretEntity(IShard shard, ulong eid, uint type, BaseEntity parent, byte parentChildIndex, byte posture, uint gunnerPoseId, Vector3 gunnerPoseOffset)
        : base(shard, eid)
    {
        AeroEntityId = new EntityId() { Backing = EntityId, ControllerId = Controller.Turret };
        Scoping = parent.Scoping;
        Type = type;
        Parent = parent;
        ParentChildIndex = parentChildIndex;
        Posture = posture;
        GunnerPoseId = gunnerPoseId;
        GunnerPoseOffset = gunnerPoseOffset;

        // BaseEntity has the Position prop and other systems may wish to use that
        // when processing this entity, EntityManagers scoping in/out logic is one such system.
        Position = parent.Position;

        HostilityInfo = parent.HostilityInfo;
        InitControllers();
        InitViews();
    }

    public BaseController Turret_BaseController { get; set; }
    public ObserverView Turret_ObserverView { get; set; }

    public INetworkPlayer ControllingPlayer { get; set; }
    public bool IsPlayerControlled => ControllingPlayer != null;

    public uint Type { get; set; }
    public BaseEntity Parent { get; set; }
    public byte ParentChildIndex { get; set; }
    public byte Posture { get; set; }
    public uint GunnerPoseId { get; set; }
    public Vector3 GunnerPoseOffset { get; set; }
    public Vector3 AimDirection { get; set; } = new Vector3(0, 1, 0);

    public void SetControllingPlayer(INetworkPlayer player)
    {
        if (player == null)
        {
            Turret_ObserverView.GunnerIdProp = new EntityId() { Backing = 0 };

            if (ControllingPlayer != null)
            {
                ControllingPlayer.CharacterEntity?.ClearAttachedTo();
                ControllingPlayer.AssignedShard?.EntityMan?.RemoveControllers(ControllingPlayer, this);
                ControllingPlayer = null;
            }
        }
        else
        {
            // Autonomous deployable turrets (Heavy Turret, Multi Turret) are AI-operated and do not support player gunners.
            // Mounting them causes client camera pitch freeze due to SDB MinPitch >= MaxPitch.
            if (Type is 12 or 19 or 20)
            {
                return;
            }

            var character = player.CharacterEntity;

            character.SetAttachedTo(new AttachedToData
            {
                Id1 = AeroEntityId,
                Id2 = Parent.AeroEntityId,
                Role = AttachedToData.AttachmentRoleType.Turret,
                Unk2 = Posture,
                Unk3 = 0,
            },
            this,
            GunnerPoseId,
            GunnerPoseOffset);

            ControllingPlayer = player;
            InitControllers();
            InitViews();
            Shard.EntityMan?.ScopeIn(character.Player, this);
        }
    }

    public void SetAimPose(Quaternion rotation)
    {
        Orientation = rotation;
        var dir = Vector3.Transform(Vector3.UnitY, rotation);
        if (dir.LengthSquared() > 0.001f)
        {
            AimDirection = Vector3.Normalize(dir);
            if (Turret_BaseController != null)
            {
                Turret_BaseController.AimDirectionProp = AimDirection;
            }
        }

        Turret_ObserverView.CurrentPoseProp = new CurrentPoseStruct
        {
            Rotation = rotation,
            ShortTime = Shard.CurrentShortTime
        };
    }

    public void SetFireBurst(uint time)
    {
        Turret_ObserverView.WeaponBurstFiredProp = time;
    }

    public void SetFireEnd(uint time)
    {
        Turret_ObserverView.WeaponBurstEndedProp = time;
    }

    public void FireProjectile(uint time, Vector3 aimDirection, Vector3? moreData = null)
    {
        if (aimDirection.LengthSquared() > 0.001f)
        {
            AimDirection = Vector3.Normalize(aimDirection);
        }

        SetFireBurst(time);

        var projFired = new AeroMessages.GSS.Turret.Event.WeaponProjectileFired
        {
            Time = time,
            Aim = AimDirection,
            HaveMoreData = (byte)(moreData.HasValue ? 1 : 0),
            MoreData = moreData ?? Vector3.Zero
        };

        Shard.EntityMan?.SendToScoped(this, projFired);

        // Resolve weapon and projectile simulation
        var weapons = SDBInterface.GetTurretWeaponsByTurretType(Type);
        TurretWeapon turretWeapon = weapons.FirstOrDefault();

        Vector3 physicalOrigin = Vector3.Zero;
        if (turretWeapon != null && turretWeapon.PhysicalOrigin != null)
        {
            physicalOrigin = SDBUtils.Vector3FromFauFau(turretWeapon.PhysicalOrigin);
        }

        var origin = Position + (physicalOrigin != Vector3.Zero
            ? Vector3.Transform(physicalOrigin, Orientation)
            : new Vector3(0, 0, 1.5f));

        var weaponInfo = turretWeapon != null ? SDBUtils.GetDetailedWeaponInfo(turretWeapon.WeaponId) : null;
        var weapon = weaponInfo?.Main;
        var ammo = weapon != null ? SDBInterface.GetAmmo(weapon.AmmoId) : null;

        float range = weapon?.Range > 0 ? weapon.Range : 150f;
        float damage = weapon?.DamagePerRound > 0 ? weapon.DamagePerRound : 85f;
        float speed = ammo?.ProjectileSpeed > 0 ? ammo.ProjectileSpeed : 120f;
        float impactRadius = ammo?.ImpactRadius ?? 0f;
        float maxRadius = ammo?.MaxRadius ?? 0f;

        var gunner = ControllingPlayer?.CharacterEntity;

        if (ammo != null && Shard.ProjectileSim != null && gunner != null)
        {
            uint trace = unchecked(_traceId++);
            Shard.ProjectileSim.FireProjectile(
                gunner,
                trace,
                origin,
                AimDirection,
                ammo,
                range,
                speed,
                impactRadius,
                maxRadius,
                damage);
        }
        else if (gunner != null && Shard.Damage != null)
        {
            // Direct hitscan / cone raycast fallback
            ResolveDirectTurretHit(gunner, origin, AimDirection, range, (int)damage);
        }
    }

    public void HandleProjectileHit(ReportProjectileHit hit)
    {
        Logger.Debug("Turret {EntityId} gunner reported projectile hit: trace={TraceRef}, time={Time}, material={Material}",
            EntityId, hit.TraceRef, hit.ShortTime, hit.PhysicsMaterialId);
    }

    private void ResolveDirectTurretHit(CharacterEntity gunner, Vector3 origin, Vector3 aimDir, float range, int damage)
    {
        uint gunnerFaction = gunner.HostilityInfo.Flags.HasFlag(HostilityInfoData.HostilityFlags.Faction)
            ? gunner.HostilityInfo.FactionId
            : 1u;

        CharacterEntity bestTarget = null;
        float bestDistSq = range * range;

        foreach (var entity in Shard.Entities.Values)
        {
            if (entity is not CharacterEntity candidate || candidate == gunner || candidate.CurrentHealth <= 0)
            {
                continue;
            }

            uint candidateFaction = candidate.HostilityInfo.Flags.HasFlag(HostilityInfoData.HostilityFlags.Faction)
                ? candidate.HostilityInfo.FactionId
                : 0u;

            if (candidateFaction == gunnerFaction || candidateFaction == 1)
            {
                continue;
            }

            var toTarget = candidate.Position - origin;
            float distSq = toTarget.LengthSquared();
            if (distSq > bestDistSq)
            {
                continue;
            }

            var dirToTarget = Vector3.Normalize(toTarget);
            float dot = Vector3.Dot(aimDir, dirToTarget);
            if (dot > 0.90f)
            {
                bestDistSq = distSq;
                bestTarget = candidate;
            }
        }

        if (bestTarget != null)
        {
            Shard.Damage.ApplyDamage(bestTarget, damage, gunner);
            Shard.EntityMan?.FlushChanges(bestTarget);

            var feedback = new HitFeedback(Shard);
            feedback.TookDebugHit(bestTarget, gunner, damage, false, false);
        }
    }

    public void SetHostilityInfo(HostilityInfoData newValue)
    {
        HostilityInfo = newValue;
        Turret_ObserverView.HostilityInfoProp = HostilityInfo;

        if (Turret_BaseController != null)
        {
            Turret_BaseController.HostilityInfoProp = HostilityInfo;
        }
    }

    private void InitControllers()
    {
        Turret_BaseController = new BaseController()
        {
            TypeProp = Type,
            ParentObjIdProp = Parent.AeroEntityId,
            ParentChildIndexProp = ParentChildIndex,
            GunnerIdProp = ControllingPlayer?.CharacterEntity?.AeroEntityId ?? new EntityId() { Backing = 0 },
            SpawnPoseProp = new SpawnPoseData() { Rotation = Quaternion.Identity, Time = Shard.CurrentTime },
            AimDirectionProp = AimDirection,
            ProcessDelayProp = new ProcessDelayData() { Unk1 = 30721, Unk2 = 236 },
            WeaponFireBaseTimeProp = new WeaponFireBaseTimeData() { ChangeTime = 0, Unk = 0 },
            AmmoProp = new AmmoData() { Ammo = [] },
            FireRateModifierProp = 1.0f,
            HostilityInfoProp = HostilityInfo,
            PersonalFactionStanceProp = null,
            ScalingLevelProp = 1,
        };
    }

    private void InitViews()
    {
        Turret_ObserverView = new ObserverView()
        {
            TypeProp = Type,
            ParentObjIdProp = Parent.AeroEntityId,
            ParentChildIndexProp = ParentChildIndex,
            GunnerIdProp = ControllingPlayer?.CharacterEntity?.AeroEntityId ?? new EntityId() { Backing = 0 },
            CurrentPoseProp = new CurrentPoseStruct() { Rotation = Quaternion.Identity, ShortTime = Shard.CurrentShortTime },
            ProcessDelayProp = new ProcessDelayData() { Unk1 = 30721, Unk2 = 236 },
            WeaponBurstFiredProp = Shard.CurrentTime,
            WeaponBurstEndedProp = Shard.CurrentTime,
            AmmoProp = new AmmoStruct() { AmmoIndex = [] },
            FireRateModifierProp = 1.0f,
            HostilityInfoProp = HostilityInfo,
            PersonalFactionStanceProp = null,
        };
    }
}
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.Physics;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.ProjectileSim.LagCompensation;

namespace GameServer.Systems.ProjectileSim;

public class ProjectileSim
{
    private readonly IShard _shard;
    private readonly Serilog.ILogger _logger;
    private readonly DebugProjectileHitCallbacks? _debugCallbacks;
    private readonly ConcurrentDictionary<(ulong EntityId, uint TraceId), ActiveProjectile> _activeProjectiles;

    // --- Hitscan lag compensation ("hitbox rewind") state ---
    //
    // Per-entity position history, refreshed once per Tick(), used to reconstruct where a
    // CharacterEntity was some time in the past so a projectile-vs-character raycast can be
    // resolved against that past position instead of the target's true current one.
    private readonly ConcurrentDictionary<ulong, PositionHistoryBuffer> _positionHistory = new();

    // Reused across ResolveProjectileHit calls within a single Tick() to avoid a fresh
    // allocation per projectile. Safe because ProjectileSim.Tick() runs single-threaded as
    // part of the shard's sequential tick order (see RewindRaycast's remarks), so nothing
    // else touches this between being cleared and consumed.
    private readonly Dictionary<ulong, Vector3> _rewindScratch = new();

    private ulong _lastHistoryCleanupTime;

    /// <summary>
    ///    Fixed lag-compensation window, in milliseconds: when resolving a projectile-vs-
    ///    character raycast, candidate target hitboxes are rewound to where they were this
    ///    many milliseconds before the current tick, rather than tested against their true
    ///    current position.
    ///
    ///    This is a disclosed simplification, not a full implementation. Correct lag
    ///    compensation rewinds each target by the SHOOTING player's own measured round-trip
    ///    time (typically half their RTT to the server), so that the raycast is resolved
    ///    against what that specific shooter actually saw on their screen. This codebase has
    ///    no per-player ping/RTT tracking anywhere (confirmed by an exhaustive search before
    ///    this was implemented), so there is no real per-player value available to use here.
    ///    100ms is a reasonable placeholder for typical broadband latency, but it is not
    ///    personalized: it will over-compensate for low-ping players and under-compensate
    ///    for high-ping ones.
    /// </summary>
    private const uint LagCompensationWindowMs = 100;

    private const uint HistoryCleanupIntervalMs = 5000;

    // Generous margin (in meters) added around a candidate's rewound position when deciding
    // whether it's even worth including in a raycast's rewind set. Purely a cost-bounding
    // heuristic (skips rewinding characters nowhere near this tick's ray segment) - it never
    // widens what the exact raycast itself considers a hit, since RewindRaycast still performs
    // a real physics-shape raycast against every entity it's given.
    private const float RewindCandidateMargin = 8f;

    public ProjectileSim(IShard shard, DebugProjectileHitCallbacks? debugCallbacks = null)
    {
        _shard = shard;
        _debugCallbacks = debugCallbacks;
        _logger = shard.Logger.ForContext<ProjectileSim>();
        _activeProjectiles = new ConcurrentDictionary<(ulong EntityId, uint TraceId), ActiveProjectile>();
    }

    public void FireProjectile(CharacterEntity entity, uint trace, Vector3 origin, Vector3 direction, Ammo ammo, float range, float projectileSpeed, float impactRadius, float maxRadius, float damage, bool isAbilityProjectile = false)
    {
        var ammoFlags = new AmmoFlags(ammo.Flags);
        bool isDrunk = DrunkMissile.IsActive(ammo);

        var velocity = projectileSpeed * direction;
        float actualSpeed = velocity.Length();
        var lifetimeMs = ammo.ConstLifetime > 0
            ? ammo.ConstLifetime
            : ComputeDefaultLifetimeMs(range, actualSpeed);
        var endPosition = origin + (velocity * (lifetimeMs / 1000f));

        var projectile = new ActiveProjectile
        {
            EntityId = entity.EntityId,
            TraceId = trace,
            Type = ammoFlags.Simulation,
            Ammo = ammo,
            Origin = origin,
            Direction = direction,
            Velocity = velocity,
            InitialVelocity = velocity,
            StartPosition = origin,
            EndPosition = endPosition,
            CurrentPosition = origin,
            PreviousPosition = origin,
            StartTime = _shard.CurrentTime,
            LifetimeMs = lifetimeMs,
            Range = range,
            BouncesRemaining = ammo.MaxBounces,
            HitsRemaining = (byte)ammo.MaxHits,
            IsAlive = true,
            HasHit = false,
            TargetEntityId = 0,
            HitEntityId = 0,
            HitPosition = Vector3.Zero,
            HitNormal = Vector3.Zero,
            AccumulatedDt = 0f,
            ImpactRadius = impactRadius,
            MaxRadius = maxRadius,
            Damage = damage,
            IsDrunk = isDrunk,
            IsAbilityProjectile = isAbilityProjectile
        };

        _activeProjectiles.TryAdd((entity.EntityId, trace), projectile);
        _logger.Debug("Spawned {Type} projectile trace={Trace}, speed={Speed}, range={Range}, lifetime={Lifetime}ms, impactRadius={ImpactRadius}, maxRadius={MaxRadius}, damage={Damage}", ammoFlags.Simulation, trace, projectileSpeed, range, lifetimeMs, impactRadius, maxRadius, damage);
        SendDebugSpawn(entity, trace, origin, direction, projectileSpeed);
    }

    /// <summary>AUDIT: DetonateProjectiles - explodes the entity's live projectiles of an ammo type where they are.</summary>
    public int DetonateProjectiles(CharacterEntity owner, uint ammoId)
    {
        int n = 0;
        foreach (var key in _activeProjectiles.Keys.Where(k => k.EntityId == owner.EntityId).ToArray())
        {
            if (!_activeProjectiles.TryGetValue(key, out var p) || p.Ammo == null || (ammoId != 0 && p.Ammo.Id != ammoId))
            {
                continue;
            }

            _activeProjectiles.TryRemove(key, out _);
            _shard.Abilities?.HandleProjectileAbility(owner, p.Ammo, p.Ammo.AbilityId != 0 ? p.Ammo.AbilityId : p.Ammo.AirburstAbilityId, p.CurrentPosition, 0);
            n++;
        }

        return n;
    }

    /// <summary>AUDIT: SetProjectileTarget - points the entity's live (homing) projectiles of an ammo type at a target.</summary>
    public int SetProjectileTarget(ulong ownerEntityId, uint ammoId, ulong targetEntityId)
    {
        int n = 0;
        foreach (var key in _activeProjectiles.Keys.Where(k => k.EntityId == ownerEntityId).ToArray())
        {
            if (_activeProjectiles.TryGetValue(key, out var p) && p.Ammo != null && (ammoId == 0 || p.Ammo.Id == ammoId))
            {
                p.TargetEntityId = targetEntityId;
                _activeProjectiles[key] = p;
                n++;
            }
        }

        return n;
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        RecordPositionHistory(currentTime);
        CleanupPositionHistory(currentTime);

        var keys = _activeProjectiles.Keys.ToArray();

        foreach (var key in keys)
        {
            if (!_activeProjectiles.TryGetValue(key, out var projectile))
            {
                continue;
            }

            if (ct.IsCancellationRequested)
            {
                break;
            }

            uint elapsedMs = (uint)(currentTime - projectile.StartTime);

            projectile.PreviousPosition = projectile.CurrentPosition;

            Vector3 basePosition;
            switch (projectile.Type)
            {
                case AmmoFlags.SimulationMode.Basic:
                    basePosition = ComputeLinearPosition(projectile, elapsedMs);
                    break;

                case AmmoFlags.SimulationMode.Linear:
                    basePosition = ComputeLinearPosition(projectile, elapsedMs);
                    break;

                case AmmoFlags.SimulationMode.Parabolic:
                    basePosition = ComputeParabolicPosition(ref projectile, elapsedMs);
                    break;

                case AmmoFlags.SimulationMode.Homing:
                    basePosition = UpdateHoming(ref projectile, elapsedMs, projectile.CurrentPosition - projectile.DrunkOffset);
                    break;

                default:
                    basePosition = projectile.CurrentPosition;
                    break;
            }

            if (projectile.IsDrunk)
            {
                float elapsedSec = elapsedMs / 1000.0f;
                float progress = projectile.LifetimeMs == 0 ? 0f : elapsedMs / (float)projectile.LifetimeMs;
                projectile.DrunkOffset = DrunkMissile.ComputeOffset(projectile.InitialVelocity, projectile.Ammo, elapsedSec, progress, projectile.TraceId);
            }
            else
            {
                projectile.DrunkOffset = Vector3.Zero;
            }

            projectile.CurrentPosition = basePosition + projectile.DrunkOffset;

            var hit = ResolveProjectileHit(projectile, currentTime);

            if (hit.Hit)
            {
                projectile.HasHit = true;
                projectile.HitEntityId = hit.HitEntityId;
                projectile.HitPosition = hit.HitPosition;
                projectile.HitNormal = hit.Normal;

                if (TryBounce(ref projectile, hit))
                {
                    // AUDIT: the ammo's touch ability runs every time the projectile touches something.
                    _shard.Abilities?.HandleProjectileAbility(GetSourceEntity(projectile), projectile.Ammo, projectile.Ammo?.TouchAbilityId ?? 0, hit.HitPosition, hit.HitEntityId);
                    projectile.PreviousPosition = hit.HitPosition;
                    _logger.Debug("Projectile trace={Trace} bounced off entity={Entity} at {Pos}", projectile.TraceId, hit.HitEntityId, hit.HitPosition);
                    SendDebugBounce(projectile, hit.HitPosition, hit.Normal);
                }
                else
                {
                    projectile.IsAlive = false;
                    projectile.HitsRemaining = 0;
                    _logger.Debug("Projectile trace={Trace} impact entity={Entity} at {Pos}", projectile.TraceId, hit.HitEntityId, hit.HitPosition);
                    var source = GetSourceEntity(projectile);
                    if (source != null)
                    {
                        _shard.Physics.HandleProjectileImpact(source, projectile.TraceId, hit, projectile.ImpactRadius, projectile.Damage, projectile.IsAbilityProjectile);
                        SendProjectileHitReported(source, projectile, hit.HitEntityId);

                        // AUDIT FIX: impact abilities of the ammo (grenade/sticky/poison/cryo effects, deployables
                        // spawned on impact, ...) were never executed; only raw damage was applied.
                        _shard.Abilities?.HandleProjectileAbility(source, projectile.Ammo, projectile.Ammo?.TouchAbilityId ?? 0, hit.HitPosition, hit.HitEntityId);
                        _shard.Abilities?.HandleProjectileAbility(source, projectile.Ammo, projectile.Ammo?.AbilityId ?? 0, hit.HitPosition, hit.HitEntityId);
                    }
                }
            }

            // AUDIT: periodic in-flight ability (e.g. trails, lingering clouds along the path).
            if (projectile.IsAlive && projectile.Ammo is { PeriodAbilityId: not 0, PeriodAbilityMs: > 0 } periodAmmo
                && elapsedMs >= projectile.LastPeriodAbilityMs + periodAmmo.PeriodAbilityMs)
            {
                projectile.LastPeriodAbilityMs = elapsedMs;
                _shard.Abilities?.HandleProjectileAbility(GetSourceEntity(projectile), periodAmmo, periodAmmo.PeriodAbilityId, projectile.CurrentPosition, 0);
            }

            if (elapsedMs >= projectile.LifetimeMs)
            {
                // AUDIT FIX: projectiles that reach the end of their life without hitting anything air-burst.
                if (projectile.IsAlive && !projectile.HasHit && projectile.Ammo is { AirburstAbilityId: not 0 } burstAmmo)
                {
                    _shard.Abilities?.HandleProjectileAbility(GetSourceEntity(projectile), burstAmmo, burstAmmo.AirburstAbilityId, projectile.CurrentPosition, 0);
                }

                _activeProjectiles.TryRemove(key, out _);
                _logger.Debug("Projectile trace={Trace} expired at {Elapsed}/{Lifetime}ms", projectile.TraceId, elapsedMs, projectile.LifetimeMs);
                SendDebugTimeout(projectile, projectile.CurrentPosition);
                continue;
            }

            if (!projectile.IsAlive)
            {
                _activeProjectiles.TryRemove(key, out _);
            }
            else
            {
                _activeProjectiles[key] = projectile;
            }
        }
    }

    /// <summary>
    ///    Resolves a single tick's projectile-vs-world raycast for <paramref name="projectile"/>,
    ///    applying hitscan lag compensation: CharacterEntity candidates near the ray segment have
    ///    their hitbox temporarily rewound to their position <see cref="LagCompensationWindowMs"/>
    ///    ago (reconstructed from <see cref="_positionHistory"/>) for the duration of this raycast
    ///    only. Non-character geometry (statics, deployables, etc.) is unaffected and is always
    ///    tested at its real, current position.
    /// </summary>
    private SegmentRaycastHit ResolveProjectileHit(ActiveProjectile projectile, ulong currentTime)
    {
        _rewindScratch.Clear();

        var compensatedTime = (uint)(currentTime > LagCompensationWindowMs ? currentTime - LagCompensationWindowMs : 0);

        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not CharacterEntity character || character.EntityId == projectile.EntityId)
            {
                continue;
            }

            if (!_positionHistory.TryGetValue(character.EntityId, out var history) ||
                !history.TryGetPositionAt(compensatedTime, out var rewoundPosition))
            {
                // No history yet for this entity (e.g. it entered the world this same tick) -
                // leave it out of the rewind set entirely, so RewindRaycast tests it at its
                // real, current physics pose instead of guessing at a compensated one.
                continue;
            }

            if (!IsNearSegment(projectile.PreviousPosition, projectile.CurrentPosition, rewoundPosition, RewindCandidateMargin))
            {
                continue;
            }

            _rewindScratch[character.EntityId] = rewoundPosition;
        }

        return _shard.Physics.RewindRaycast(projectile.PreviousPosition, projectile.CurrentPosition, projectile.EntityId, _rewindScratch);
    }

    /// <summary>
    ///    Records every live CharacterEntity's current position into its
    ///    <see cref="PositionHistoryBuffer"/>, once per Tick(). Entities without a buffer yet
    ///    get one created on demand.
    /// </summary>
    private void RecordPositionHistory(ulong currentTime)
    {
        var timestamp = (uint)currentTime;

        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not CharacterEntity character)
            {
                continue;
            }

            var buffer = _positionHistory.GetOrAdd(character.EntityId, static _ => new PositionHistoryBuffer());
            buffer.Record(timestamp, character.Position);
        }
    }

    /// <summary>
    ///    Drops history buffers for entities that are no longer in the shard (disconnected
    ///    players, despawned NPCs, ...), so <see cref="_positionHistory"/> doesn't grow
    ///    unbounded over a long-running shard. Runs at most once every
    ///    <see cref="HistoryCleanupIntervalMs"/> rather than every tick.
    /// </summary>
    private void CleanupPositionHistory(ulong currentTime)
    {
        if (currentTime - _lastHistoryCleanupTime < HistoryCleanupIntervalMs)
        {
            return;
        }

        _lastHistoryCleanupTime = currentTime;

        foreach (var entityId in _positionHistory.Keys)
        {
            if (!_shard.Entities.ContainsKey(entityId))
            {
                _positionHistory.TryRemove(entityId, out _);
            }
        }
    }

    /// <summary>
    ///    True if <paramref name="point"/> is within <paramref name="margin"/> of the closest
    ///    point on segment [<paramref name="from"/>, <paramref name="to"/>]. Used purely to
    ///    cheaply skip candidates that couldn't plausibly be hit, before doing the real
    ///    physics-shape raycast.
    /// </summary>
    private static bool IsNearSegment(Vector3 from, Vector3 to, Vector3 point, float margin)
    {
        var segment = to - from;
        var lengthSq = segment.LengthSquared();
        var t = lengthSq > 1e-6f ? Vector3.Dot(point - from, segment) / lengthSq : 0f;
        t = Math.Clamp(t, 0f, 1f);
        var closest = from + (segment * t);
        return Vector3.DistanceSquared(closest, point) <= margin * margin;
    }

    private static uint ComputeDefaultLifetimeMs(float range, float speed)
    {
        float computedMs = ((range / Math.Max(speed, 0.001f)) * 1000f) + 0.5f;
        uint ms = (uint)Math.Max(0f, computedMs);
        return ms == 0 ? 1u : Math.Min(ms, 5000u);
    }

    private static Vector3 ComputeLinearPosition(ActiveProjectile proj, uint elapsedMs)
    {
        float t = Math.Min(1f, (float)elapsedMs / proj.LifetimeMs);
        return Vector3.Lerp(proj.StartPosition, proj.EndPosition, t);
    }

    private static Vector3 ComputeParabolicPosition(ref ActiveProjectile proj, uint elapsedMs)
    {
        uint clampedElapsedMs = Math.Min(elapsedMs, proj.LifetimeMs);
        float t = clampedElapsedMs / 1000.0f;
        var gravityAccel = new Vector3(0f, 0f, -proj.Ammo.Gravity);
        proj.Velocity = proj.InitialVelocity + (gravityAccel * t);
        return proj.StartPosition + (proj.InitialVelocity * t) + (gravityAccel * (0.5f * t * t));
    }

    private Vector3 UpdateHoming(ref ActiveProjectile proj, uint elapsedMs, Vector3 basePosition)
    {
        if (proj.TargetEntityId != 0 && _shard.Entities.TryGetValue(proj.TargetEntityId, out var target))
        {
            var targetPos = target.Position;
            var toTarget = Vector3.Normalize(targetPos - basePosition);
            float homingStrength = proj.Ammo.HomingStrength * 0.01f;
            proj.Velocity = Vector3.Lerp(proj.Velocity, homingStrength * toTarget, 0.1f);
            basePosition += proj.Velocity * 0.05f;
        }
        else
        {
            float t = Math.Min(1f, (float)elapsedMs / proj.LifetimeMs);
            basePosition = Vector3.Lerp(proj.StartPosition, proj.EndPosition, t);
        }

        return basePosition;
    }

    private bool TryBounce(ref ActiveProjectile proj, SegmentRaycastHit hit)
    {
        if (proj.BouncesRemaining <= 0)
        {
            return false;
        }

        var velocityDir = Vector3.Normalize(proj.Velocity);
        var bounceAngle = Vector3.Dot(-velocityDir, hit.Normal);

        float threshold = proj.Ammo.BounceCos;
        if (hit.Normal.Z < 1f)
        {
            threshold = proj.Ammo.SlopeBounceCos;
        }

        if (bounceAngle < threshold)
        {
            return false;
        }

        var reflected = Vector3.Reflect(velocityDir, hit.Normal);

        var speedScale = proj.Ammo.BounceElasticity * proj.Ammo.BounceFriction;
        proj.Velocity = reflected * proj.Ammo.ProjectileSpeed * Math.Max(speedScale, 0f);
        proj.CurrentPosition = hit.HitPosition;
        proj.BouncesRemaining--;

        return true;
    }

    private CharacterEntity GetSourceEntity(ActiveProjectile proj)
    {
        if (_shard.Entities.TryGetValue(proj.EntityId, out var entity))
        {
            return entity as CharacterEntity;
        }

        return null;
    }

    /// <summary>
    /// AUDIT: retail 1.7 server confirms the shooter's hits with CombatController::ProjectileHitReported on the
    /// unreliable channel (2016-11-15 capture: 844 of 847 events carry the low 16 bits of PRNG.Trace(fireTime, round)
    /// of one of the player's FireWeaponProjectile shots; Unk3=1 for weapon hits on an entity, Unk3=3 with Unk2=0 for
    /// ability projectile impacts). Unk2 on weapon hits is not derivable from the capture (uniform 0..255); the
    /// trace's third byte is used as a stand-in.
    /// </summary>
    private void SendProjectileHitReported(CharacterEntity source, ActiveProjectile projectile, ulong hitEntityId)
    {
        if (source is not { IsPlayerControlled: true } || source.Player?.NetChannels == null)
        {
            return;
        }

        if (hitEntityId == 0 && !projectile.IsAbilityProjectile)
        {
            return;
        }

        var msg = new AeroMessages.GSS.Character.Event.ProjectileHitReported
        {
            TraceRef = (ushort)projectile.TraceId,
            ShortTime = _shard.CurrentShortTime,
            Unk2 = projectile.IsAbilityProjectile ? (byte)0 : (byte)(projectile.TraceId >> 16),
            Unk3 = projectile.IsAbilityProjectile ? (byte)3 : (byte)1,
        };

        try
        {
            source.Player.NetChannels[ChannelType.UnreliableGss].SendMessage(msg, source.EntityId);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "ProjectileHitReported not sent");
        }
    }

    private void SendDebugSpawn(CharacterEntity entity, uint traceId, Vector3 origin, Vector3 direction, float speed)
    {
        _debugCallbacks?.SendDebugProjectileSpawn(entity, traceId, origin, direction, speed);
    }

    private void SendDebugBounce(ActiveProjectile proj, Vector3 position, Vector3 normal)
    {
        var source = GetSourceEntity(proj);
        if (source != null)
        {
            _debugCallbacks?.SendDebugProjectileBounce(source, proj.TraceId, position, normal);
        }
    }

    private void SendDebugTimeout(ActiveProjectile proj, Vector3 position)
    {
        var source = GetSourceEntity(proj);
        if (source != null)
        {
            var timeoutDirection = Vector3.Normalize(proj.Direction);
            _debugCallbacks?.SendDebugProjectileTimeout(source, proj.TraceId, position, timeoutDirection);
        }
    }
}

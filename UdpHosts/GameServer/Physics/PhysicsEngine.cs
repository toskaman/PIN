#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Trees;
using BepuUtilities;
using BepuUtilities.Memory;
using DebugPipeProto;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Combat;
using GameServer.Systems.SystemEvents;
using Serilog;
using Shared.Collision;
using Shared.Collision.ZoneLoading;

namespace GameServer.Physics;

/// <summary>
///    Runs physics simulations (primarily hit detection)
/// </summary>
public partial class PhysicsEngine : IDisposable
{
    public const float TargetTimestepDuration = 50; // (1/20f)
    public const float TargetDebugTickDuration = 200;

    private readonly ILogger _logger;
    private readonly EventBus _eventBus;
    private readonly ZoneLoader _zoneLoader;
    private readonly RigidBodyLoader _rigidBodyLoader;
    /// <summary>
    /// Release 2026-10-15: Bepu's Simulation and BufferPool are not thread-safe. Packet handlers of different clients run
    /// in parallel (Shard.NetworkTick Parallel.ForEach) and called UpdateEntity/raycasts concurrently with each other;
    /// a GameServer AccessViolation in BroadPhase tree refinement was reproduced during a long sweep. Every public entry
    /// point that touches the simulation now takes this gate (re-entrant within a thread).
    /// </summary>
    public readonly object SimulationGate = new();

    internal readonly Dictionary<BodyHandle, ulong> _bodyToEntityId = [];
    internal readonly Dictionary<ulong, BodyHandle> _entityIdToBody = [];
    private readonly Dictionary<ulong, AssetCompoundKey> _entityIdToAssetKey = [];
    private readonly PhysicsEngineSettings _settings;

    private readonly TypedIndex _fallbackShape;
    private int _debugEntityIndex = -1;
    private double _debugTimeAccumulator;

    public PhysicsEngine(PhysicsEngineSettings settings, EventBus eventBus, DebugProjectileHitCallbacks? debugProjectileHitCallbacks = null)
    {
        _settings = settings;
        _eventBus = eventBus;
        _logger = Log.Logger.ForContext<PhysicsEngine>();
        DebugProjectileHitCallbacks = debugProjectileHitCallbacks;

        // Release gate 2026-09-28: several shards now run side by side, each with its own dispatcher; cap the
        // workers per simulation so N shards do not oversubscribe the CPU with spinning worker threads.
        var targetThreadCount = int.Clamp(Environment.ProcessorCount / 2, 1, 4);

        BufferPool = new BufferPool();
        ThreadDispatcher = new ThreadDispatcher(targetThreadCount);
        Simulation = Simulation.Create(BufferPool, new NarrowPhaseCallbacks(), new PoseIntegratorCallbacks(new Vector3(0, 0, -8)), new SolveDescription(8, 1));

        _fallbackShape = Simulation.Shapes.Add(new Sphere(0.1f));

        _zoneLoader = new ZoneLoader(Simulation, BufferPool, ThreadDispatcher, _settings.MapsPath, _settings.CachePath);
        _rigidBodyLoader = new RigidBodyLoader(Simulation, BufferPool, ThreadDispatcher, _settings.AssetDBPath, _settings.CachePath);
        PoseLoader = new PoseLoader.PoseLoader(_settings.AssetDBPath);

        if (_settings.EnableDebugPipe)
        {
            DebugInitialize(_settings.IsDebugPipeClient, _settings.ZoneId);
        }

        if (_settings.LoadMapsCollision)
        {
            LoadZone(_settings.ZoneId);
        }
        else if (_settings.ZoneId == 448)
        {
            // Load localized Copacabana hub chunks for fast startup and accurate ground collision
            _zoneLoader.LoadChunksNear(_settings.ZoneId, new Vector3(-380.0f, -428.0f, 428.5f), 500f, _settings.ForceReload);
            _zoneLoader.LoadChunksNear(_settings.ZoneId, new Vector3(170f, 260f, 492f), 400f, _settings.ForceReload);
            ZoneFileTimestamp = _zoneLoader.LastZoneTimestamp;
        }
    }

    public long? ZoneFileTimestamp { get; private set; }

    public Simulation Simulation { get; protected set; }
    public BufferPool BufferPool { get; private set; }
    public ThreadDispatcher ThreadDispatcher { get; private set; }

    /// <summary>Timesteps skipped because nothing was awake (diagnostics).</summary>
    public long SkippedIdleTimesteps { get; private set; }
    public double TimeAccumulator { get; protected set; }
    public PoseLoader.PoseLoader PoseLoader { get; private set; }
    private DebugProjectileHitCallbacks? DebugProjectileHitCallbacks { get; set; }

    private bool _disposed;

    /// <summary>
    ///    Releases the BepuPhysics simulation, thread dispatcher, and buffer pool.
    ///    Must be called before this instance is garbage collected, or the BufferPool's
    ///    debug-build finalizer will assert ("Memory leak warning!") and crash the process.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Simulation?.Dispose();
        DisposeStreaming();
        ThreadDispatcher?.Dispose();
        BufferPool?.Clear();

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): updates <see cref="ZoneFileTimestamp"/> for a zone without
    /// loading any of its collision geometry. Used by a runtime zone switch, where the timestamp must
    /// match the zone being sent to the client but a full blocking zone load is not affordable.
    /// </summary>
    public long? LoadZoneTimestamp(uint zoneId)
    {
        var ts = _zoneLoader.ReadZoneTimestamp(zoneId);
        if (ts.HasValue)
        {
            ZoneFileTimestamp = ts.Value;
        }

        return ts;
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): loads only the collision chunks within <paramref name="radius"/>
    /// of <paramref name="center"/>, mirroring what the constructor already does for the startup zone's
    /// hubs. Also refreshes <see cref="ZoneFileTimestamp"/> for that zone.
    /// </summary>
    public int LoadChunksNear(uint zoneId, Vector3 center, float radius)
    {
        lock (SimulationGate)
        {
            var count = _zoneLoader.LoadChunksNear(zoneId, center, radius, _settings.ForceReload);

            if (_zoneLoader.LastZoneTimestamp.HasValue)
            {
                ZoneFileTimestamp = _zoneLoader.LastZoneTimestamp.Value;
            }

            return count;
        }
    }

    public void LoadZone(uint zoneId)
    {
        lock (SimulationGate)
        {
            var ts = _zoneLoader.LoadZone(zoneId, _settings.ForceReload);
            if (ts.HasValue)
            {
                ZoneFileTimestamp = ts.Value;
            }
            else if (_zoneLoader.LastZoneTimestamp.HasValue)
            {
                ZoneFileTimestamp = _zoneLoader.LastZoneTimestamp.Value;
            }
        }
    }

    public StaticDescription[] LoadRigidBody(string assetId)
    {
        return _rigidBodyLoader.Load(assetId);
    }

    /// <summary>
    /// Called instead of <see cref="Tick"/> while nobody is in the shard: no simulation step (nothing observes it,
    /// and static queries do not need one) and no accumulated catch-up burst when a player arrives.
    /// </summary>
    public void Idle()
    {
        TimeAccumulator = 0;
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        lock (SimulationGate)
        {
            TimeAccumulator += deltaTime;
            while (!ct.IsCancellationRequested && TimeAccumulator >= TargetTimestepDuration)
            {
                DebugProcessMessages();

                // Release gate 2026-09-28 (performance): with no awake body (an empty zone) a timestep only wakes the
                // dispatcher's worker threads, which spin; a headless idle server burned ~90 % of a core this way.
                if (Simulation.Bodies.ActiveSet.Count > 0)
                {
                    Simulation.Timestep(TargetTimestepDuration, ThreadDispatcher);
                }
                else
                {
                    SkippedIdleTimesteps++;
                }

                TimeAccumulator -= TargetTimestepDuration;
            }

            if (!ct.IsCancellationRequested && !_settings.IsDebugPipeClient)
            {
                _debugTimeAccumulator += deltaTime;
                if (_debugTimeAccumulator >= TargetDebugTickDuration)
                {
                    DebugSendTickUpdate();
                    _debugTimeAccumulator = 0;
                }
            }
        }
    }

    public BodyHandle CreateKineticEntity(CharacterEntity entity)
    {
        lock (SimulationGate)
        {
            if (_entityIdToBody.ContainsKey(entity.EntityId))
            {
                RemoveEntity(entity); // never leave an orphan body: a second Add for the same entity leaked the first one
            }

            _logger.Debug("CreateKineticEntity Character {entityId}", entity.EntityId);
            var pose = new RigidPose { Position = entity.Position, Orientation = Quaternion.Inverse(entity.Orientation) };
            AssetCompoundKey key = GetCharacterPoseAsset(entity);
            var shape = GetAssetShape(key);
            var body = Simulation.Bodies.Add(BodyDescription.CreateKinematic(pose, shape, -1));
            _bodyToEntityId[body] = entity.EntityId;
            _entityIdToBody[entity.EntityId] = body;
            _entityIdToAssetKey[entity.EntityId] = key;

            _ = DebugPipe?.SendAsync(new PipeMessage
            {
                CreateKineticEntity = new CreateKineticEntity
                {
                    EntityId = entity.EntityId,
                    Pose = pose.ToProto(),
                    Shape = new PipeCollisionShape
                    {
                        AssetId = key.AssetId,
                        Offset = key.Offset.ToProto(),
                        Scale = key.Scale,
                    },
                }
            });

            return body;
        }
    }

    public BodyHandle CreateKineticEntity(BaseEntity entity)
    {
        lock (SimulationGate)
        {
            if (_entityIdToBody.ContainsKey(entity.EntityId))
            {
                RemoveEntity(entity); // never leave an orphan body: a second Add for the same entity leaked the first one
            }

            _logger.Debug("CreateKineticEntity Base {entityId}", entity.EntityId);
            var assetId = entity.Collision.HitboxCollisionId;
            var offset = Vector3.Zero;
            var scale = entity.Collision.Scale;
            var pose = new RigidPose { Position = entity.Position, Orientation = Quaternion.Inverse(entity.Orientation) };
            var key = new AssetCompoundKey(assetId, offset, scale);
            var shape = GetAssetShape(key);
            var body = Simulation.Bodies.Add(BodyDescription.CreateKinematic(pose, shape, -1));
            _bodyToEntityId[body] = entity.EntityId;
            _entityIdToBody[entity.EntityId] = body;
            _entityIdToAssetKey[entity.EntityId] = key;

            _ = DebugPipe?.SendAsync(new PipeMessage
            {
                CreateKineticEntity = new CreateKineticEntity
                {
                    EntityId = entity.EntityId,
                    Pose = pose.ToProto(),
                    Shape = new PipeCollisionShape
                    {
                        AssetId = assetId,
                        Offset = offset.ToProto(),
                        Scale = scale,
                    }
                }
            });

            return body;
        }
    }

    public void UpdateEntity(CharacterEntity entity)
    {
        lock (SimulationGate)
        {
            if (!float.IsFinite(entity.Position.X) || !float.IsFinite(entity.Position.Y) || !float.IsFinite(entity.Position.Z))
            {
                return; // a NaN/infinite pose corrupts the broad-phase tree
            }

            if (!_entityIdToBody.ContainsKey(entity.EntityId))
            {
                return;
            }

            var bodyHandle = _entityIdToBody[entity.EntityId];
            var body = Simulation.Bodies[bodyHandle];
            ref var currentPose = ref body.Pose;
            var currentShape = body.Collidable.Shape;
            AssetCompoundKey key = GetCharacterPoseAsset(entity);
            var shape = GetAssetShape(key);

            var orientation = Quaternion.Inverse(entity.Orientation);
            if (currentPose.Position != entity.Position || currentPose.Orientation != orientation || currentShape != shape)
            {
                _entityIdToAssetKey[entity.EntityId] = key;
                body.Awake = true;
                body.SetShape(shape);
                currentPose.Position = entity.Position;
                currentPose.Orientation = orientation;
            }
        }
    }

    public void UpdateEntity(BaseEntity entity)
    {
        lock (SimulationGate)
        {
            if (!float.IsFinite(entity.Position.X) || !float.IsFinite(entity.Position.Y) || !float.IsFinite(entity.Position.Z))
            {
                return; // a NaN/infinite pose corrupts the broad-phase tree
            }

            if (!_entityIdToBody.ContainsKey(entity.EntityId))
            {
                return;
            }

            var bodyHandle = _entityIdToBody[entity.EntityId];
            ref var currentPose = ref Simulation.Bodies[bodyHandle].Pose;

            var orientation = Quaternion.Inverse(entity.Orientation);
            if (currentPose.Position != entity.Position || currentPose.Orientation != orientation)
            {
                var body = Simulation.Bodies[bodyHandle];
                body.Awake = true;
                currentPose.Position = entity.Position;
                currentPose.Orientation = orientation;
            }
        }
    }

    public bool HasEntity(IEntity entity)
    {
        lock (SimulationGate)
        {
            return _entityIdToBody.ContainsKey(entity.EntityId);
        }
    }

    public void RemoveEntity(IEntity entity)
    {
        lock (SimulationGate)
        {
            if (!_entityIdToBody.ContainsKey(entity.EntityId))
            {
                _logger.Warning("RemoveEntity was called for {entity} but there is no body!", entity.ToString());
                return;
            }

            var bodyHandle = _entityIdToBody[entity.EntityId];
            _entityIdToAssetKey.Remove(entity.EntityId);
            _entityIdToBody.Remove(entity.EntityId);
            _bodyToEntityId.Remove(bodyHandle);
            Simulation.Bodies.Remove(bodyHandle);

            _ = DebugPipe?.SendAsync(new PipeMessage
            {
                RemoveEntity = new RemoveEntity
                {
                    EntityId = entity.EntityId,
                }
            });
        }
    }

    public SegmentRaycastHit SegmentRayCast(Vector3 from, Vector3 to, ulong ignoreEntityId)
    {
        lock (SimulationGate)
        {
            var hitResult = default(SegmentRaycastHit);
            var direction = Vector3.Normalize(to - from);
            var distance = Vector3.Distance(from, to);

            if (distance < 0.01f)
            {
                return hitResult;
            }

            var hitHandler = default(RayHitHandler);
            hitHandler.T = distance;
            hitHandler.AvoidSourceBody = ignoreEntityId != 0;
            hitHandler.SourceBody = _entityIdToBody.GetValueOrDefault(ignoreEntityId);

            Simulation.RayCast(from, direction, distance, BufferPool, ref hitHandler);

            if (hitHandler.T < distance)
            {
                hitResult.Hit = true;
                hitResult.T = hitHandler.T;
                hitResult.HitPosition = from + (direction * hitHandler.T);
                hitResult.Normal = hitHandler.Normal;
                hitResult.ChildIndex = hitHandler.ChildIndex;
                hitResult.Collidable = hitHandler.HitCollidable;

                // Only a body-owned collidable has a body handle. A read on a
                // static collidable (zone terrain, with LoadMapsCollision on)
                // stops the process with a Bepu assertion.
                hitResult.HitEntityId = hitHandler.HitCollidable.Mobility != CollidableMobility.Static
                    ? _bodyToEntityId.GetValueOrDefault(hitHandler.HitCollidable.BodyHandle)
                    : 0;
            }

            return hitResult;
        }
    }

    /// <summary>
    ///    Performs a segment raycast as though the given entities' hitboxes were at
    ///    past positions rather than their current simulated ones - i.e. hitscan lag
    ///    compensation ("hitbox rewind"). For each entry in <paramref name="rewoundPositions"/>,
    ///    the corresponding body is temporarily moved to that position, the raycast is
    ///    performed, and every moved body is restored to its exact original pose
    ///    before this method returns (including on exceptions, via try/finally).
    ///
    ///    This relies on <see cref="GameServer.Shard"/>'s single-threaded tick order: by the time
    ///    <c>ProjectileSim.Tick</c>/<c>WeaponSim.Tick</c> run, <c>Physics.Tick</c> (and its
    ///    <c>Simulation.Timestep</c> call) has already fully completed for this frame, so
    ///    there is no concurrent physics stepping that could observe or interfere with the
    ///    temporarily-rewound poses.
    ///
    ///    Only position is rewound; orientation is left at its current (present-time) value,
    ///    since <see cref="GameServer.Systems.ProjectileSim.LagCompensation.PositionHistoryBuffer"/> only records
    ///    positions, not orientations.
    /// </summary>
    /// <param name="from">Ray origin.</param>
    /// <param name="to">Ray end point.</param>
    /// <param name="ignoreEntityId">Entity ID whose own body should not be able to self-hit (typically the shooter).</param>
    /// <param name="rewoundPositions">Map of entity ID to the position that entity's hitbox should be temporarily placed at for this raycast.</param>
    public SegmentRaycastHit RewindRaycast(Vector3 from, Vector3 to, ulong ignoreEntityId, IReadOnlyDictionary<ulong, Vector3> rewoundPositions)
    {
        lock (SimulationGate)
        {
            if (rewoundPositions.Count == 0)
            {
                return SegmentRayCast(from, to, ignoreEntityId);
            }

            var savedPoses = new List<(BodyHandle Handle, RigidPose Pose)>(rewoundPositions.Count);

            try
            {
                foreach (var (entityId, rewoundPosition) in rewoundPositions)
                {
                    if (!_entityIdToBody.TryGetValue(entityId, out var bodyHandle) || !Simulation.Bodies.BodyExists(bodyHandle))
                    {
                        continue;
                    }

                    var body = Simulation.Bodies[bodyHandle];
                    savedPoses.Add((bodyHandle, body.Pose));
                    body.Awake = true;
                    body.Pose.Position = rewoundPosition;

                    // Mutating Pose directly does not touch the broad phase's cached
                    // bounding box for this body - that only happens automatically as
                    // part of Simulation.Timestep(), which we deliberately are NOT
                    // calling here (this is a point-in-time query, not a simulation
                    // step). Without this, Simulation.RayCast's broad-phase tree
                    // traversal prunes the body using its STALE (pre-rewind) bounds
                    // and the raycast below can silently miss a body that should have
                    // been hit at its rewound position.
                    Simulation.Bodies.UpdateBounds(bodyHandle);
                }

                return SegmentRayCast(from, to, ignoreEntityId);
            }
            finally
            {
                foreach (var (bodyHandle, pose) in savedPoses)
                {
                    if (!Simulation.Bodies.BodyExists(bodyHandle))
                    {
                        continue;
                    }

                    var body = Simulation.Bodies[bodyHandle];
                    body.Awake = true;
                    body.Pose = pose;

                    // Symmetric with the rewind above: restore the broad phase's
                    // bounds to match the restored (true, present-time) pose so a
                    // subsequent plain SegmentRayCast/RewindRaycast call - or the
                    // next Simulation.Timestep()'s own bounds refresh - isn't left
                    // looking at bounds computed for the temporarily-rewound pose.
                    Simulation.Bodies.UpdateBounds(bodyHandle);
                }
            }
        }
    }

    /// <summary>
    /// Probe ground height at the specified position.
    /// </summary>
    /// <param name="position">Position to test.</param>
    /// <param name="walkableEntityId">Optional walkable entity ID.</param>
    /// <param name="probeUp">The probe start height above the position, in meters.</param>
    /// <param name="probeDown">The probe depth below the start, in meters.</param>
    /// <returns>Z coordinate of ground hit, or null if no hit.</returns>
    public float? GetGroundHeight(Vector3 position, ulong walkableEntityId = 0, float probeUp = 40f, float probeDown = 120f)
    {
        lock (SimulationGate)
        {
            var from = position + new Vector3(0f, 0f, probeUp);
            var distance = probeUp + probeDown;

            var hitHandler = default(RayHitHandler);
            hitHandler.T = distance;
            hitHandler.StaticsOnly = true;
            if (walkableEntityId != 0 && _entityIdToBody.TryGetValue(walkableEntityId, out var walkableBody))
            {
                hitHandler.HasWalkableBody = true;
                hitHandler.WalkableBody = walkableBody;
            }

            Simulation.RayCast(from, new Vector3(0f, 0f, -1f), distance, BufferPool, ref hitHandler);

            if (hitHandler.T < distance)
            {
                return from.Z - hitHandler.T;
            }

            return null;
        }
    }

    public void HandleProjectileImpact(CharacterEntity source, uint trace, SegmentRaycastHit hit, float impactRadius, float damage, bool isAbilityProjectile = false)
    {
        DebugProjectileHitCallbacks?.SendDebugProjectileImpact(source, trace, hit.HitPosition, hit.Normal);

        int damageAmount = Math.Max(0, (int)MathF.Round(damage));
        if (damageAmount <= 0)
        {
            return;
        }

        if (hit.HitEntityId != 0)
        {
            bool emittedDirectHit = TryEmitDirectHit(source, trace, hit.Collidable, hit.ChildIndex, hit.HitPosition, hit.HitEntityId, damageAmount, isAbilityProjectile);
            if (!emittedDirectHit)
            {
                EmitGenericProjectileHit(hit.HitEntityId, damageAmount, source?.EntityId ?? 0, isAbilityProjectile, isSplash: false);
            }
        }

        if (impactRadius > 0f)
        {
            var targets = QueryEntityIdsInSphere(hit.HitPosition, impactRadius, source?.EntityId ?? 0);
            foreach (var targetId in targets)
            {
                if (targetId == hit.HitEntityId)
                {
                    continue;
                }

                EmitGenericProjectileHit(targetId, damageAmount, source?.EntityId ?? 0, isAbilityProjectile, isSplash: true);
            }
        }
    }

    public List<ulong> QueryEntityIdsInSphere(Vector3 center, float radius, ulong ignoreEntityId)
    {
        lock (SimulationGate)
        {
            var results = new List<ulong>();
            if (radius <= 0f)
            {
                return results;
            }

            bool hasIgnoreBody = _entityIdToBody.TryGetValue(ignoreEntityId, out var ignoreBody);
            var enumerator = new EntitySphereEnumerator
            {
                Center = center,
                Radius = radius,
                IgnoreEntityId = ignoreEntityId,
                IgnoreBody = ignoreBody,
                HasIgnoreBody = hasIgnoreBody,
                Engine = this,
                Results = results,
                Seen = new HashSet<ulong>()
            };

            Simulation.BroadPhase.GetOverlaps(center - new Vector3(radius), center + new Vector3(radius), BufferPool, ref enumerator);
            return results;
        }
    }

    public bool TryGetActivePoseShapeData(CollidableReference collidable, int childIndex, out ActivePoseShapeData shapeData)
    {
        lock (SimulationGate)
        {
            shapeData = default;

            var body = Simulation.Bodies[collidable.BodyHandle];
            var shape = body.Collidable.Shape;
            if (!_poseCompoundToAssetId.TryGetValue(shape, out var poseId))
            {
                return false;
            }

            if (!_assetIdToPoseCompoundData.TryGetValue(poseId, out var poseData))
            {
                return false;
            }

            return poseData.TryGetValue(childIndex, out shapeData);
        }
    }

    public (bool, Vector3, ulong) TargetRayCast(Vector3 origin, Vector3 direction, CharacterEntity source, float maxRange = 500f)
    {
        lock (SimulationGate)
        {
            bool outHit = false;
            Vector3 outPos = Vector3.Zero;
            ulong outEnt = 0;

            var hitHandler = default(RayHitHandler);
            hitHandler.T = maxRange;
            hitHandler.AvoidSourceBody = true;
            hitHandler.SourceBody = _entityIdToBody.GetValueOrDefault(source.EntityId);
            Simulation.RayCast(origin, direction, float.MaxValue, BufferPool, ref hitHandler);
            if (hitHandler.T < maxRange)
            {
                outHit = true;
                outPos = origin + (direction * hitHandler.T);
                outEnt = hitHandler.HitCollidable.Mobility != CollidableMobility.Static
                    ? _bodyToEntityId.GetValueOrDefault(hitHandler.HitCollidable.BodyHandle)
                    : 0;
            }

            return (outHit, outPos, outEnt);
        }
    }

    private static bool SphereIntersectsAabb(Vector3 center, float radius, Vector3 min, Vector3 max)
    {
        var closest = Vector3.Clamp(center, min, max);
        var delta = center - closest;
        return delta.LengthSquared() <= radius * radius;
    }

    private bool TryEmitDirectHit(CharacterEntity source, uint trace, CollidableReference collidable, int childIndex, Vector3 hitPosition, ulong hitEntityId, int damageAmount, bool isAbilityProjectile)
    {
        if (collidable.Mobility != CollidableMobility.Kinematic)
        {
            return false;
        }

        var bodyPosition = Simulation.Bodies[collidable.BodyHandle].Pose.Position;
        bodyPosition.Z -= 0.9f;
        DebugProjectileHitCallbacks?.SendDebugProjectilePoseHit(source, trace, hitPosition, bodyPosition);

        if (hitEntityId == 0)
        {
            return false;
        }

        if (!TryGetActivePoseShapeData(collidable, childIndex, out var poseShapeData))
        {
            return false;
        }

        var physicsMaterial = SDBInterface.GetPhysicsMaterial((uint)poseShapeData.Material);

        var headshot = poseShapeData.ShapeFlags.Headshot;
        var crit = physicsMaterial?.IsCritHit == 1;
        var damageMod = poseShapeData.DamageMod;

        _logger.Debug("ProjectileSim Impact on {ShapeName} (headshot={Headshot}, crit={Crit}, damageMod={DamageMod})", poseShapeData.Name, headshot, crit, damageMod);
        _eventBus.Enqueue(new ProjectileHitEvent(poseShapeData.Name, hitEntityId, damageAmount, source.EntityId, headshot, crit, damageMod, isAbilityProjectile));
        return true;
    }

    private void EmitGenericProjectileHit(ulong targetId, int damageAmount, ulong sourceId, bool isAbilityProjectile, bool isSplash)
    {
        if (damageAmount <= 0)
        {
            return;
        }

        _eventBus.Enqueue(new ProjectileHitEvent("body", targetId, damageAmount, sourceId, false, false, -1f, isAbilityProjectile, isSplash));
    }

    partial void DebugInitialize(bool isDebugPipeClient, uint zoneId);

    private BodyDescription CreateTestBall(Vector3 pos)
    {
        var bulletShape = new Sphere(3f);
        var bulletDescription = BodyDescription.CreateDynamic(new Vector3(), bulletShape.ComputeInertia(100), new(Simulation.Shapes.Add(bulletShape), 0.1f), 0.01f);
        bulletDescription.Pose.Position = pos;
        Simulation.Bodies.Add(bulletDescription);
        return bulletDescription;
    }

    private struct RayHitHandler : IRayHitHandler
    {
        public float T;
        public CollidableReference HitCollidable;
        public bool AvoidSourceBody;
        public bool StaticsOnly;
        public bool HasWalkableBody;
        public BodyHandle WalkableBody;
        public BodyHandle SourceBody;
        public Vector3 Normal;
        public int ChildIndex;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool AllowTest(CollidableReference collidable)
        {
            // StaticsOnly accepts static geometry, plus one optional walkable body
            if (StaticsOnly && collidable.Mobility != CollidableMobility.Static
                && !(HasWalkableBody && collidable.BodyHandle.Equals(WalkableBody)))
            {
                return false;
            }

            if (AvoidSourceBody && collidable.Mobility != CollidableMobility.Static && collidable.BodyHandle.Equals(SourceBody))
            {
                return false;
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool AllowTest(CollidableReference collidable, int childIndex)
        {
            if (StaticsOnly && collidable.Mobility != CollidableMobility.Static
                && !(HasWalkableBody && collidable.BodyHandle.Equals(WalkableBody)))
            {
                return false;
            }

            if (AvoidSourceBody && collidable.Mobility != CollidableMobility.Static && collidable.BodyHandle.Equals(SourceBody))
            {
                return false;
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void OnRayHit(in RayData ray, ref float maximumT, float t, Vector3 normal, CollidableReference collidable, int childIndex)
        {
            maximumT = t;
            T = t;
            HitCollidable = collidable;
            Normal = normal;
            ChildIndex = childIndex;
        }
    }

    private struct EntitySphereEnumerator : IBreakableForEach<CollidableReference>
    {
        public Vector3 Center;
        public float Radius;
        public ulong IgnoreEntityId;
        public BodyHandle IgnoreBody;
        public bool HasIgnoreBody;
        public PhysicsEngine Engine;
        public List<ulong> Results;
        public HashSet<ulong> Seen;

        public bool LoopBody(CollidableReference collidable)
        {
            if (collidable.Mobility == CollidableMobility.Static)
            {
                return true;
            }

            var bodyHandle = collidable.BodyHandle;
            if (HasIgnoreBody && bodyHandle.Equals(IgnoreBody))
            {
                return true;
            }

            if (!Engine._bodyToEntityId.TryGetValue(bodyHandle, out var entityId))
            {
                return true;
            }

            if (entityId == IgnoreEntityId || !Seen.Add(entityId))
            {
                return true;
            }

            var body = Engine.Simulation.Bodies[bodyHandle];
            var shape = body.Collidable.Shape;
            if (!shape.Exists)
            {
                return true;
            }

            Engine.Simulation.Shapes[shape.Type].ComputeBounds(shape.Index, body.Pose, out var min, out var max);
            if (SphereIntersectsAabb(Center, Radius, min, max))
            {
                Results.Add(entityId);
            }

            return true;
        }
    }
}

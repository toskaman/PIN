using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GameServer.Data;
using GameServer.Entities;
using GameServer.Entities.Outpost;
using GameServer.GRPC;
using GameServer.Physics;
using GameServer.Systems.Admin;
using GameServer.Systems.Aptitude;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.Chat;
using GameServer.Systems.Combat;
using GameServer.Systems.Encounters;
using GameServer.Systems.EntityManager;
using GameServer.Systems.Friends;
using GameServer.Systems.Loot;
using GameServer.Systems.MovementRelay;
using GameServer.Systems.NpcDeath;
using GameServer.Systems.PlayerRespawn;
using GameServer.Systems.ProjectileSim;
using GameServer.Systems.Spawners;
using GameServer.Systems.SystemEvents;
using GameServer.Systems.Vendor;
using GameServer.Systems.Warfront;
using GameServer.Systems.WeaponSim;
using Shared.Common;
using Shared.Udp;

namespace GameServer;

public class Shard : IShard
{
    private const double _networkTickRateMs = 1000.0 / 20.0; // 50ms

    /// <summary>Tick period of an empty shard in multi-shard mode (5 Hz).</summary>
    public const double IdleTickRateMs = 200.0;
    private readonly double _gameTickRateMs;

    private long _startTime;
    private double _lastNetTick;

    public Shard(double gameTickRate, ulong instanceId, GameServerSettings settings, IPacketSender sender, Serilog.ILogger logger)
    {
        _gameTickRateMs = gameTickRate * 1000.0;
        InstanceId = instanceId;
        Settings = settings;
        ZoneId = settings.ZoneId;
        Sender = sender;
        Logger = logger;
        Clients = new ConcurrentDictionary<uint, INetworkPlayer>();
        Entities = new ConcurrentDictionary<ulong, IEntity>();
        Encounters = new ConcurrentDictionary<ulong, IEncounter>();
        Outposts = new ConcurrentDictionary<uint, IDictionary<uint, OutpostEntity>>();
        EventBus = new EventBus();
        var debugCallbacks = new DebugProjectileHitCallbacks(this);
        Physics = new PhysicsEngine(new()
        {
            ZoneId = Settings.ZoneId,
            MapsPath = Settings.MapsPath,
            AssetDBPath = Settings.AssetDBPath,
            LoadMapsCollision = Settings.LoadMapsCollision,
            IsDebugPipeClient = false,
            EnableDebugPipe = false,
            CachePath = Settings.CachePath,
            ForceReload = Settings.ForceReloadZone
        },
        EventBus,
        debugCallbacks);
        AI = new AIEngine(this);
        Movement = new MovementRelay(this);
        Abilities = new AbilitySystem(this);
        EntityMan = new EntityManager(this);
        EncounterMan = new EncounterManager(this);
        Hives = new Systems.World.HiveIndex(
            string.IsNullOrWhiteSpace(Settings.CachePath) ? "runtime-data" : Settings.CachePath,
            Settings.ZoneId);
        ZoneTransitions = new Systems.World.ZoneTransitionService(this);
        NavMesh = new Systems.World.Navigation.NavMeshService();
        WeaponSim = new WeaponSim(this);
        ProjectileSim = new ProjectileSim(this, debugCallbacks);
        Chat = new ChatService(this, EventBus);
        Squads = new Systems.Squads.SquadService(this);
        Admin = new AdminService(this);
        var npcDeathRules = new StandardNpcDeathRules();
        Damage = new DamageSystem(EventBus, this, npcDeathRules);
        Combat = new CombatSim(EventBus, EntityMan, Damage, this);
        CharacterLifecycle = new CharacterLifecycleService(this, EventBus, new StandardCharacterLifecycleRules());
        PlayerRespawn = new PlayerRespawnService(this, EventBus, new StandardPlayerRespawnRules(), CharacterLifecycle);
        Loot = new LootService(this);
        Friends = new FriendService(this);
        Vendors = new VendorService(this);
        NpcDeath = new NpcDeathService(this, EventBus, npcDeathRules);
        Spawners = new AmbientSpawnerService(this, EventBus);
        Missions = new Systems.Missions.MissionService(this, EventBus);
        Fabrication = new Systems.Fabrication.FabricationService(this);
        Warfront = new WarfrontDirector(this);
    }

    public event Action<INetworkPlayer> PlayerDisconnected;

    public DateTime StartTime => DateTimeExtensions.Epoch.AddSeconds(_startTime);
    public IDictionary<ulong, IEntity> Entities { get; protected set; }
    public IDictionary<ulong, IEncounter> Encounters { get; protected set; }
    public IDictionary<uint, IDictionary<uint, OutpostEntity>> Outposts { get; protected set; }
    public IDictionary<uint, INetworkPlayer> Clients { get; }
    public EventBus EventBus { get; }
    public PhysicsEngine Physics { get; }
    public AIEngine AI { get; }
    public MovementRelay Movement { get; }
    public EntityManager EntityMan { get; }
    public EncounterManager EncounterMan { get; }
    public Systems.World.HiveIndex Hives { get; }
    public Systems.World.ZoneTransitionService ZoneTransitions { get; }
    public Systems.World.Navigation.NavMeshService NavMesh { get; }
    public AbilitySystem Abilities { get; }
    public ProjectileSim ProjectileSim { get; }
    public WeaponSim WeaponSim { get; }
    public ChatService Chat { get; }
    public Systems.Squads.SquadService Squads { get; private set; }
    public AdminService Admin { get; }
    public DamageSystem Damage { get; }
    public CombatSim Combat { get; }
    public CharacterLifecycleService CharacterLifecycle { get; }
    public PlayerRespawnService PlayerRespawn { get; }
    public LootService Loot { get; }
    public FriendService Friends { get; private set; }
    public VendorService Vendors { get; }
    public NpcDeathService NpcDeath { get; }
    public AmbientSpawnerService Spawners { get; }
    public Systems.Missions.IMissionService Missions { get; }
    public Systems.Fabrication.IFabricationService Fabrication { get; private set; }
    public IWarfrontDirector Warfront { get; }
    public ulong InstanceId { get; }

    /// <summary>Multi-shard host (release gate 2026-09-28); null in legacy single-shard mode.</summary>
    public Systems.World.ShardHost Host { get; set; }

    public void ShareSocialServices(Systems.Squads.SquadService squads, FriendService friends, Systems.Fabrication.IFabricationService fabrication = null)
    {
        if (squads != null && !ReferenceEquals(squads, Squads))
        {
            Squads = squads;
            squads.Track(this);
        }

        if (friends != null)
        {
            Friends = friends;
        }

        if (fabrication != null)
        {
            Fabrication = fabrication;
        }
    }
    public uint ZoneId { get; private set; }
    public ulong CurrentTimeLong { get; private set; }
    public uint CurrentTime => unchecked((uint)CurrentTimeLong);
    public ushort CurrentShortTime => unchecked((ushort)CurrentTime);
    public Serilog.ILogger Logger { get; }
    public GameServerSettings Settings { get; }
    private IPacketSender Sender { get; }
    private readonly object _zoneActivationLock = new();
    private ulong _lastInventoryAutosave;

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): see the interface doc on <see cref="IShard.ActivateZone"/>.
    /// This is a single-shard zone switch (no second GameServer process, no MatrixServer routing) -
    /// the pragmatic fix for "Unable to load the required zone": the client was rejecting the
    /// EnterZone message for zone 162 because NetworkPlayer.EnterZone always sent
    /// Physics.ZoneFileTimestamp, which only ever reflected whatever zone was loaded at process
    /// startup (448). Loading the target zone's physics/collision here, before EnterZone builds
    /// its message, makes that timestamp (and the zone's entities) actually match.
    /// </summary>
    public void ActivateZone(uint zoneId)
    {
        lock (_zoneActivationLock)
        {
            if (zoneId == ZoneId)
            {
                return;
            }

            var previousZoneId = ZoneId;
            Logger.Information("Shard activating zone {NewZoneId} (was hosting {OldZoneId})", zoneId, previousZoneId);

            // Step 1 - the timestamp. This is the part that actually fixes "Unable to load the
            // required zone": NetworkPlayer.EnterZone sends Physics.ZoneFileTimestamp alongside the
            // target ZoneId, and the client rejects the pair when that timestamp still belongs to
            // whichever zone was loaded at process startup. Deliberately a header-only read and NOT
            // a full LoadZone - this runs on the thread serving the transition, and processing every
            // collision chunk of a zone can block it long enough for the client to time out, which
            // would turn the fix into a different failure.
            Physics?.LoadZoneTimestamp(zoneId);

            // Step 2 - the shard now *is* this zone. Must happen before entity activation, because
            // EntityManager.TempSpawnTestEntities branches on _shard.ZoneId to decide what to spawn.
            ZoneId = zoneId;

            // Step 3 - deployables / meldings / outposts / hub NPCs for the new zone. Idempotent,
            // so re-entering a previously activated zone does not duplicate anything.
            EntityMan?.ActivateZoneEntities(zoneId);

            // Step 3b - PIN RECONSTRUCTION FIX (BUG-0083): spawn the zone's Titan World Boss, if it
            // hosts one (the raid/operation instance zones reachable via BaseController.MatchQueue -
            // see EncounterManager.SpawnInstanceBossIfNeeded). Idempotent per zone id, same as Step 3.
            // Previously nothing on the ActivateZone path ever spawned a boss, so a player who
            // matchmade into e.g. Operation Miru via the dungeon-finder UI arrived in an empty zone.
            EncounterMan?.SpawnInstanceBossIfNeeded(zoneId);

            // Step 4 - best-effort, bounded collision load for the new zone (see method doc).
            LoadCollisionForActivatedZone(zoneId);
        }
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): loads static collision for a newly activated zone on a
    /// strict budget. Server-side statics are only used for raycasts/hitscan here, so this is a
    /// quality improvement rather than a requirement for the transition itself - which is why every
    /// failure is swallowed and why, by default, only one hub's worth of chunks is loaded (mirroring
    /// what PhysicsEngine's constructor already does for the startup zone). A full zone load happens
    /// only when the operator explicitly opted into it via the LoadMapsCollision setting.
    /// Known limitation: ZoneLoader adds statics additively and has no unload path, so the previous
    /// zone's collision stays resident in the simulation after a switch.
    /// </summary>
    private void LoadCollisionForActivatedZone(uint zoneId)
    {
        if (Physics == null)
        {
            return;
        }

        try
        {
            if (Settings?.LoadMapsCollision == true)
            {
                Physics.LoadZone(zoneId);
                return;
            }

            if (!Outposts.TryGetValue(zoneId, out var zoneOutposts) || zoneOutposts.Count == 0)
            {
                return;
            }

            const float hubRadius = 400f;

            foreach (var outpost in zoneOutposts.Values)
            {
                Physics.LoadChunksNear(zoneId, outpost.Position, hubRadius);
                break;
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Collision load for activated zone {ZoneId} failed; transition continues without it", zoneId);
        }
    }

    public void Run(CancellationToken ct)
    {
        Utils.RunThread(RunThread, ct);
    }

    public void NetworkTick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        // Handle timeout, reliable retransmission, normal rx/tx
        var now = DateTime.Now;
        var timedOut = new ConcurrentBag<INetworkPlayer>();

        Parallel.ForEach(Clients.Values, client =>
        {
            // BUG-0145: silence is measured on RECEIVED datagrams; NetLastActive also moves on every send, so a
            // client that crashed or was killed was never timed out (the server kept sending to it) and stayed in
            // its shard forever as a ghost (story sequences ran for it, instances were never released).
            var lastHeard = client is NetworkClient heard ? heard.NetLastReceived : client.NetLastActive;
            if (client.NetClientStatus is ClientStatus.Connected or ClientStatus.Idle && (now - lastHeard) > TimeSpan.FromSeconds(60))
            {
                timedOut.Add(client);
            }
            else
            {
                client.NetworkTick(deltaTime, currentTime, ct);
            }
        });

        foreach (var client in timedOut)
        {
            Logger.Information("Client {SocketId} timed out (no packets for 60s), migrating out", client.SocketId);
            MigrateOut(client);
        }
    }

    public bool Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        CurrentTimeLong = currentTime;

        // TestDrive: runs queued test-hub work on this shard's thread (no-op when the hub is off).
        Systems.TestDrive.TestDriveHub.Pump(this);

        AI.Tick(deltaTime, currentTime, ct);
        // Release gate 2026-09-28 (performance): an empty shard does not step its physics world (measured: ~90 % of a
        // core on an idle server, mostly Bepu broadphase refinement and spinning worker threads).
        if (Clients.Count > 0)
        {
            Physics.Tick(deltaTime, currentTime, ct);
            Physics.StreamCollision(ZoneId, PlayerPositionsForStreaming(), currentTime);
        }
        else
        {
            Physics.Idle();
        }
        EntityMan.Tick(deltaTime, currentTime, ct);
        EncounterMan.Tick(deltaTime, currentTime, ct);
        Abilities.Tick(deltaTime, currentTime, ct);
        WeaponSim.Tick(deltaTime, currentTime, ct);
        ProjectileSim.Tick(deltaTime, currentTime, ct);
        Damage.Tick(deltaTime, currentTime, ct);
        CharacterLifecycle.Tick(deltaTime, currentTime, ct);
        PlayerRespawn.Tick(deltaTime, currentTime, ct);
        Spawners?.Tick(deltaTime, currentTime, ct);
        Warfront?.Tick(deltaTime, currentTime, ct);
        Missions?.Tick(deltaTime, currentTime, ct);
        Fabrication?.Tick(deltaTime, currentTime, ct);
        Loot?.Tick(deltaTime, currentTime, ct);
        Vendors?.Tick(deltaTime, currentTime, ct);
        EventBus.Flush();

        if (currentTime >= _lastInventoryAutosave + Systems.Persistence.InventoryAutosave.IntervalMs)
        {
            _lastInventoryAutosave = currentTime;
            Systems.Persistence.InventoryAutosave.SaveDirty(Clients.Values);
        }

        return true;
    }

    private readonly List<System.Numerics.Vector3> _streamPositions = new();

    private List<System.Numerics.Vector3> PlayerPositionsForStreaming()
    {
        _streamPositions.Clear();
        foreach (var client in Clients.Values)
        {
            if (client.CharacterEntity is { } body)
            {
                _streamPositions.Add(body.Position);
            }
        }

        return _streamPositions;
    }

    public bool MigrateOut(INetworkPlayer player)
    {
        if (player != null && Clients.TryGetValue(player.SocketId, out var current) && ReferenceEquals(current, player) &&
            ((ICollection<KeyValuePair<uint, INetworkPlayer>>)Clients).Remove(new KeyValuePair<uint, INetworkPlayer>(player.SocketId, player)))
        {
            // BUG-0145: a session already replaced by a newer, loaded session of the same character (the client was
            // killed or crashed, then logged in again) must not save its stale state over the live one nor remove
            // the live character entity / weapon state, which share its character id.
            bool replaced = player.CharacterId != 0 && System.Linq.Enumerable.Any(Host?.AllClients ?? Clients.Values, c =>
                !ReferenceEquals(c, player) && c.CharacterId == player.CharacterId && c.CharacterEntity != null);
            if (player.CharacterEntity != null && !replaced)
            {
                uint zoneId = player.CurrentZone?.ID ?? ZoneId;
                uint timePlayed = player.ConnectedAt > 0 && CurrentTime > player.ConnectedAt ? (uint)((CurrentTime - player.ConnectedAt) / 1000) : 0;
                var pos = player.CharacterEntity.Position;
                uint health = (uint)Math.Max(0, player.CharacterEntity.CurrentHealth);

                LocalCharacterPersistence.SaveCharacterSession(
                    player.CharacterId,
                    zoneId,
                    player.CurrentOutpostId,
                    timePlayed,
                    pos.X,
                    pos.Y,
                    pos.Z,
                    health);

                if (GRPCService.IsAvailable())
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await GRPCService.SaveCharacterSessionDataAsync(player.CharacterId, zoneId, 0, timePlayed);
                        }
                        catch (Exception ex)
                        {
                            Logger.Error(ex, "Failed to persist character session via GRPC for character {CharacterId}", player.CharacterId);
                        }
                    });
                }
            }

            // Release gate 2026-09-28: never lose loot/crafting on disconnect.
            if (!replaced)
            {
                Systems.Persistence.InventoryAutosave.SaveNow(player);
                Systems.Persistence.InventoryAutosave.Forget(player.CharacterId);
            }

            if (Entities.TryGetValue(player.CharacterId, out var own) && (!replaced || ReferenceEquals(own, player.CharacterEntity)))
            {
                EntityMan.Remove(player.CharacterId);
            }

            if (player.CharacterEntity != null && !replaced)
            {
                WeaponSim?.ForgetEntity(player.CharacterEntity.EntityId);
            }

            EntityMan.RemoveVehiclesOwnedBy(player);
            EntityMan.OnPlayerLeft(player);
            EncounterMan?.OnPlayerLeft(player);
            Admin.ClearPlayer(player);
            PlayerDisconnected?.Invoke(player);
            return true;
        }

        return false;
    }

    public bool MigrateIn(INetworkPlayer player)
    {
        if (Clients.ContainsKey(player.SocketId))
        {
            return true;
        }

        player.Init(this);

        Clients.Add(player.SocketId, player);

        return true;
    }

    public async Task<bool> SendAsync(Memory<byte> packet, IPEndPoint endPoint)
    {
        return await Sender.SendAsync(packet, endPoint);
    }

    public ulong GetNextGuid(byte type = 0)
    {
        return GuidService.GetNext(this, type);
    }

    protected virtual bool ShouldNetworkTick(double deltaTime, ulong currentTime)
    {
        return deltaTime >= _networkTickRateMs;
    }

    private void RunThread(CancellationToken ct)
    {
        _startTime = (long)DateTime.Now.UnixTimestamp();
        _lastNetTick = 0;

        var stopwatch = new Stopwatch();
        var lastTime = 0.0;
        var lastTickTime = 0.0;

        stopwatch.Start();

        while (!ct.IsCancellationRequested)
        {
            var currentUnixTimestamp = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var currentTime = stopwatch.Elapsed.TotalMilliseconds;

            // Limit loop speed so we don't cook the CPU. Release gate 2026-09-28: a hosted shard with nobody in it
            // (preloaded open world) keeps simulating at IdleTickRateMs instead of 60 Hz.
            var tickBudgetMs = Host != null && Clients.Count == 0 ? IdleTickRateMs : _gameTickRateMs;
            var sleepTime = (int)(tickBudgetMs - (currentTime - lastTime));
            if (sleepTime > 0)
            {
                Thread.Sleep(sleepTime);
                currentTime = stopwatch.Elapsed.TotalMilliseconds;
            }

            var delta = currentTime - lastTickTime;

            try
            {
                if (ShouldNetworkTick(currentTime - _lastNetTick, currentUnixTimestamp))
                {
                    NetworkTick(currentTime - _lastNetTick, currentUnixTimestamp, ct);
                    _lastNetTick = currentTime;
                }

                if (!Tick(delta, currentUnixTimestamp, ct))
                {
                    break;
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Exception in Shard Tick / NetworkTick loop");
            }

            lastTime = stopwatch.Elapsed.TotalMilliseconds;
            lastTickTime = currentTime;
        }

        stopwatch.Stop();
    }

    public void Dispose()
    {
        Physics?.Dispose();
    }
}

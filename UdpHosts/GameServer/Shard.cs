using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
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
using GameServer.Systems.WeaponSim;
using Shared.Common;
using Shared.Udp;

namespace GameServer;

public class Shard : IShard
{
    private const double _networkTickRate = 1.0 / 20.0;

    private long _startTime;
    private double _lastNetTick;

    public Shard(double gameTickRate, ulong instanceId, GameServerSettings settings, IPacketSender sender, Serilog.ILogger logger)
    {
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
    public AdminService Admin { get; }
    public DamageSystem Damage { get; }
    public CombatSim Combat { get; }
    public CharacterLifecycleService CharacterLifecycle { get; }
    public PlayerRespawnService PlayerRespawn { get; }
    public LootService Loot { get; }
    public FriendService Friends { get; }
    public VendorService Vendors { get; }
    public NpcDeathService NpcDeath { get; }
    public AmbientSpawnerService Spawners { get; }
    public Systems.Missions.IMissionService Missions { get; }
    public Systems.Fabrication.IFabricationService Fabrication { get; }
    public ulong InstanceId { get; }
    public uint ZoneId { get; private set; }
    public ulong CurrentTimeLong { get; private set; }
    public uint CurrentTime => unchecked((uint)CurrentTimeLong);
    public ushort CurrentShortTime => unchecked((ushort)CurrentTime);
    public Serilog.ILogger Logger { get; }
    public GameServerSettings Settings { get; }
    private IPacketSender Sender { get; }

    public void Run(CancellationToken ct)
    {
        Utils.RunThread(RunThread, ct);
    }

    public void NetworkTick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        // Handle timeout, reliable retransmission, normal rx/tx
        var now = DateTime.Now;
        List<INetworkPlayer> timedOut = null;
        foreach (var client in Clients.Values)
        {
            if (client.NetClientStatus is ClientStatus.Connected or ClientStatus.Idle && (now - client.NetLastActive) > TimeSpan.FromSeconds(60))
            {
                timedOut ??= new List<INetworkPlayer>();
                timedOut.Add(client);
            }
            else
            {
                client.NetworkTick(deltaTime, currentTime, ct);
            }
        }

        if (timedOut != null)
        {
            foreach (var client in timedOut)
            {
                Logger.Information("Client {SocketId} timed out (no packets for 60s), migrating out", client.SocketId);
                MigrateOut(client);
            }
        }
    }

    public bool Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        CurrentTimeLong = currentTime;

        AI.Tick(deltaTime, currentTime, ct);
        Physics.Tick(deltaTime, currentTime, ct);
        EntityMan.Tick(deltaTime, currentTime, ct);
        EncounterMan.Tick(deltaTime, currentTime, ct);
        Abilities.Tick(deltaTime, currentTime, ct);
        WeaponSim.Tick(deltaTime, currentTime, ct);
        ProjectileSim.Tick(deltaTime, currentTime, ct);
        Damage.Tick(deltaTime, currentTime, ct);
        CharacterLifecycle.Tick(deltaTime, currentTime, ct);
        PlayerRespawn.Tick(deltaTime, currentTime, ct);
        Spawners?.Tick(deltaTime, currentTime, ct);
        EventBus.Flush();

        return true;
    }

    public bool MigrateOut(INetworkPlayer player)
    {
        if (Clients.ContainsKey(player.SocketId))
        {
            if (player.CharacterEntity != null && GRPCService.IsAvailable())
            {
                uint zoneId = player.CurrentZone?.ID ?? ZoneId;
                uint timePlayed = player.ConnectedAt > 0 && CurrentTime > player.ConnectedAt ? (CurrentTime - player.ConnectedAt) / 1000 : 0;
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

            if (Entities.ContainsKey(player.CharacterId))
            {
                EntityMan.Remove(player.CharacterId);
            }

            Clients.Remove(player.SocketId);
            EntityMan.OnPlayerLeft(player);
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
        return deltaTime >= _networkTickRate;
    }

    private void RunThread(CancellationToken ct)
    {
        _startTime = (long)DateTime.Now.UnixTimestamp();
        _lastNetTick = 0;

        var stopwatch = new Stopwatch();
        var lastTime = 0.0;

        stopwatch.Start();

        while (!ct.IsCancellationRequested)
        {
            // (ulong)(DateTime.Now.UnixTimestamp() * 1000);
            var currentUnixTimestamp = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var currentTime = unchecked((ulong)stopwatch.Elapsed.TotalMilliseconds);
            var delta = currentTime - lastTime;

            if (ShouldNetworkTick(currentTime - _lastNetTick, currentUnixTimestamp))
            {
                NetworkTick(currentTime - _lastNetTick, currentUnixTimestamp, ct);
                _lastNetTick = currentTime;
            }

            if (!Tick(delta, currentUnixTimestamp, ct))
            {
                break;
            }

            lastTime = currentTime;
            _ = Thread.Yield();
        }

        stopwatch.Stop();
    }
}
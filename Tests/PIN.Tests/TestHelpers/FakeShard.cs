using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GameServer;
using GameServer.Entities;
using GameServer.Entities.Outpost;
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
using GameServer.Systems.PlayerRespawn;
using GameServer.Systems.ProjectileSim;
using GameServer.Systems.SystemEvents;
using GameServer.Systems.Vendor;
using GameServer.Systems.WeaponSim;
using Serilog;

namespace PIN.Tests.TestHelpers;

public class FakeShard : IShard, IDisposable
{
    private ulong _nextGuid = 100_000;

    public FakeShard()
    {
        Logger = new LoggerConfiguration().CreateLogger();
        Entities = new ConcurrentDictionary<ulong, IEntity>();
        Clients = new ConcurrentDictionary<uint, INetworkPlayer>();
        Encounters = new ConcurrentDictionary<ulong, IEncounter>();
        Outposts = new ConcurrentDictionary<uint, IDictionary<uint, OutpostEntity>>();
        EventBus = new EventBus();
        Settings = new GameServerSettings();
        ZoneTransitions = new GameServer.Systems.World.ZoneTransitionService(this);
        Movement = new MovementRelay(this);
        NavMesh = new GameServer.Systems.World.Navigation.NavMeshService();
        Damage = new DamageSystem(EventBus, this, new GameServer.Systems.NpcDeath.StandardNpcDeathRules());
        EntityMan = new EntityManager(this);
        Abilities = new AbilitySystem(this);
        Warfront = new GameServer.Systems.Warfront.WarfrontDirector(this);
        CharacterLifecycle = new CharacterLifecycleService(this, EventBus, new StandardCharacterLifecycleRules());
        PlayerRespawn = new PlayerRespawnService(this, EventBus, new StandardPlayerRespawnRules(), CharacterLifecycle);
        Squads = new GameServer.Systems.Squads.SquadService(this);
        Chat = new ChatService(this, EventBus);
    }

    public event Action<INetworkPlayer>? PlayerDisconnected;

    public ulong InstanceId { get; set; } = 1;
    public IDictionary<uint, INetworkPlayer> Clients { get; }
    public IDictionary<ulong, IEntity> Entities { get; }
    public IDictionary<ulong, IEncounter> Encounters { get; }
    public IDictionary<uint, IDictionary<uint, OutpostEntity>> Outposts { get; }
    public PhysicsEngine Physics { get; set; } = null!;
    public AIEngine AI { get; set; } = null!;
    public MovementRelay Movement { get; set; } = null!;
    public EntityManager EntityMan { get; set; } = null!;
    public EncounterManager EncounterMan { get; set; } = null!;
    public GameServer.Systems.World.HiveIndex Hives { get; set; } = null!;
    public GameServer.Systems.World.ZoneTransitionService ZoneTransitions { get; set; } = null!;
    public GameServer.Systems.World.Navigation.NavMeshService NavMesh { get; set; } = null!;
    public AbilitySystem Abilities { get; set; } = null!;
    public ProjectileSim ProjectileSim { get; set; } = null!;
    public WeaponSim WeaponSim { get; set; } = null!;
    public ChatService Chat { get; set; } = null!;
    public GameServer.Systems.Squads.SquadService Squads { get; set; } = null!;
    public AdminService Admin { get; set; } = null!;
    public DamageSystem Damage { get; set; } = null!;
    public GameServer.Systems.Combat.CombatSim Combat { get; set; } = null!;
    public CharacterLifecycleService CharacterLifecycle { get; set; } = null!;
    public PlayerRespawnService PlayerRespawn { get; set; } = null!;
    public LootService Loot { get; set; } = null!;
    public FriendService Friends { get; set; } = null!;
    public VendorService Vendors { get; set; } = null!;
    public GameServer.Systems.NpcDeath.NpcDeathService NpcDeath { get; set; } = null!;
    public GameServer.Systems.Spawners.AmbientSpawnerService Spawners { get; set; } = null!;
    public GameServer.Systems.Missions.IMissionService Missions { get; set; } = null!;
    public GameServer.Systems.Fabrication.IFabricationService Fabrication { get; set; } = null!;
    public GameServer.Systems.Warfront.IWarfrontDirector Warfront { get; set; } = null!;
    public uint ZoneId { get; set; } = 448;
    public ILogger Logger { get; set; }
    public GameServerSettings Settings { get; set; }
    public EventBus EventBus { get; }
    public ulong CurrentTimeLong { get; set; } = 1000;
    public uint CurrentTime => unchecked((uint)CurrentTimeLong);

    public ulong GetNextGuid(byte type = 0) => (Interlocked.Increment(ref _nextGuid) << 8) | type;

    // PIN RECONSTRUCTION FIX (BUG-0072): minimal test-double implementation of IShard.ActivateZone.
    // Mirrors Shard.ActivateZone's behavior (update ZoneId, load physics for the zone, spawn its
    // entities) without the production locking, since tests construct/use a FakeShard single-threaded.
    public void ActivateZone(uint zoneId)
    {
        if (zoneId == ZoneId)
        {
            return;
        }

        Physics?.LoadZone(zoneId);
        ZoneId = zoneId;
        EntityMan?.ActivateZoneEntities(zoneId);
        EncounterMan?.SpawnInstanceBossIfNeeded(zoneId);
    }

    public void Run(CancellationToken ct)
    {
    }

    public bool Tick(double deltaTime, ulong currentTime, CancellationToken ct) => true;

    public void NetworkTick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
    }

    public bool MigrateOut(INetworkPlayer player)
    {
        PlayerDisconnected?.Invoke(player);
        return true;
    }

    public bool MigrateIn(INetworkPlayer player) => true;

    public Task<bool> SendAsync(Memory<byte> packet, IPEndPoint endPoint) => Task.FromResult(true);

    public void Dispose()
    {
        Physics?.Dispose();
    }
}

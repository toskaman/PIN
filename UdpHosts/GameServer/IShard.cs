using System;
using System.Collections.Generic;
using System.Threading;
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
using GameServer.Systems.NpcDeath;
using GameServer.Systems.PlayerRespawn;
using GameServer.Systems.ProjectileSim;
using GameServer.Systems.Spawners;
using GameServer.Systems.SystemEvents;
using GameServer.Systems.Vendor;
using GameServer.Systems.WeaponSim;
using Serilog;
using Shared.Udp;

namespace GameServer;

public interface IShard : IPacketSender, IDisposable
{
    event Action<INetworkPlayer> PlayerDisconnected;

    ulong InstanceId { get; }
    IDictionary<uint, INetworkPlayer> Clients { get; }
    IDictionary<ulong, IEntity> Entities { get; }
    IDictionary<ulong, IEncounter> Encounters { get; }
    IDictionary<uint, IDictionary<uint, OutpostEntity>> Outposts { get; }
    PhysicsEngine Physics { get; }
    AIEngine AI { get; }
    MovementRelay Movement { get; }
    EntityManager EntityMan { get; }
    EncounterManager EncounterMan { get; }
    Systems.World.HiveIndex Hives { get; }
    Systems.World.ZoneTransitionService ZoneTransitions { get; }
    Systems.World.Navigation.NavMeshService NavMesh { get; }
    AbilitySystem Abilities { get; }
    ProjectileSim ProjectileSim { get; }
    WeaponSim WeaponSim { get; }
    ChatService Chat { get; }
    Systems.Squads.SquadService Squads { get; }
    AdminService Admin { get; }
    DamageSystem Damage { get; }

    /// <summary>
    /// PIN RECONSTRUCTION AUDIT FIX: CombatSim was present on the concrete Shard class but absent
    /// from IShard, preventing any interface-typed reference from accessing it without a downcast.
    /// </summary>
    CombatSim Combat { get; }

    CharacterLifecycleService CharacterLifecycle { get; }
    PlayerRespawnService PlayerRespawn { get; }
    LootService Loot { get; }
    FriendService Friends { get; }
    VendorService Vendors { get; }

    /// <summary>
    /// PIN RECONSTRUCTION AUDIT FIX: NpcDeathService was present on the concrete Shard class but
    /// absent from IShard, preventing interface-typed access without a downcast.
    /// </summary>
    NpcDeathService NpcDeath { get; }

    AmbientSpawnerService Spawners { get; }
    Systems.Missions.IMissionService Missions { get; }
    Systems.Fabrication.IFabricationService Fabrication { get; }
    Systems.Warfront.IWarfrontDirector Warfront { get; }
    uint ZoneId { get; }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): makes this shard the active host for <paramref name="zoneId"/>,
    /// loading its physics collision (so <see cref="PhysicsEngine.ZoneFileTimestamp"/> matches what the
    /// client expects for that zone - this is what "Unable to load the required zone" was actually
    /// failing on) and spawning its zone entities (deployables/meldings/outposts) the first time this
    /// zone is activated. No-ops if this zone id is already the active one. This is a single-shard
    /// zone switch, not true multi-zone hosting: every connected player moves with the shard when it
    /// activates a new zone, since there is still only one GameServer process/shard.
    /// </summary>
    void ActivateZone(uint zoneId);
    ILogger Logger { get; }
    GameServerSettings Settings { get; }
    EventBus EventBus { get; }

    int CurrentPlayers => Clients.Count;

    ulong CurrentTimeLong { get; }
    uint CurrentTime => unchecked((uint)CurrentTimeLong);
    ushort CurrentShortTime => unchecked((ushort)CurrentTime);

    ulong GetNextGuid(byte type = 0);
    void Run(CancellationToken ct);
    bool Tick(double deltaTime, ulong currentTime, CancellationToken ct);
    void NetworkTick(double deltaTime, ulong currentTime, CancellationToken ct);
    bool MigrateOut(INetworkPlayer player);
    bool MigrateIn(INetworkPlayer player);

    /// <summary>Makes this shard use server-wide squad, friend and nanoprinter services (no-op for test shards).</summary>
    void ShareSocialServices(Systems.Squads.SquadService squads, FriendService friends, Systems.Fabrication.IFabricationService fabrication = null)
    {
    }

    /// <summary>Multi-shard host this shard belongs to, or null in legacy single-shard mode (release gate 2026-09-28).</summary>
    Systems.World.ShardHost Host => null;

    /// <summary>Every connected player on the server (all shards) - for whispers, squads, friends and army chat.</summary>
    IEnumerable<INetworkPlayer> GlobalClients => Host?.AllClients ?? Clients.Values;

    /// <summary>
    /// Removes a player from this shard for a zone transfer: scopes the character out, clears its effects and
    /// physics body, but does not persist or fire <see cref="PlayerDisconnected"/> (the player stays connected).
    /// </summary>
    bool DetachPlayer(INetworkPlayer player)
    {
        if (!Clients.ContainsKey(player.SocketId))
        {
            return false;
        }

        if (player.CharacterEntity != null && Entities.ContainsKey(player.CharacterEntity.EntityId))
        {
            EntityMan?.Remove(player.CharacterEntity.EntityId);
        }

        Clients.Remove(player.SocketId);
        EntityMan?.RemoveVehiclesOwnedBy(player);
        EntityMan?.OnPlayerLeft(player);
        EncounterMan?.OnPlayerLeft(player);
        Admin?.ClearPlayer(player);
        if (player.CharacterEntity != null)
        {
            WeaponSim?.ForgetEntity(player.CharacterEntity.EntityId);
        }

        return true;
    }

    /// <summary>Adds a transferred player (already re-homed) to this shard. The entity registers on EnterZoneAck.</summary>
    bool AttachPlayer(INetworkPlayer player)
    {
        Clients[player.SocketId] = player;
        if (player.CharacterEntity != null)
        {
            if (Physics != null && !Physics.HasEntity(player.CharacterEntity))
            {
                Physics.CreateKineticEntity(player.CharacterEntity);
            }

            CharacterLifecycle?.OnCharacterCreated(player.CharacterEntity);
        }

        return true;
    }
}
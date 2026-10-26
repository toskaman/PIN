using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Serilog;

namespace GameServer.Systems.World;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): one shard per zone and one shard per party for instance zones.
/// <para>
/// Before this, the GameServer process had a single <see cref="Shard"/> and <c>NetworkPlayer.EnterZone</c>
/// called <c>ActivateZone</c>, which switched the zone, physics and entities of every connected player.
/// The protocol already carries a per-zone <c>InstanceId</c> in <c>EnterZone</c>, i.e. retail moved players
/// between zone instances; this host reproduces that inside one process.
/// </para>
/// <para>
/// A zone change keeps the player's in-memory character and inventory (the local store does not persist
/// every inventory change): the player is detached from the source shard (entity scoped out, effects
/// cleared, physics removed), re-homed, and attached to the target shard; the regular ExitZone /
/// EnterZone / EnterZoneAck sequence then registers it there.
/// </para>
/// </summary>
public sealed class ShardHost : IDisposable
{
    /// <summary>Open-world zones kept loaded (New Eden, Sertao, Devil's Tusk).</summary>
    public static readonly IReadOnlyList<uint> OpenWorldZones = [448, 1030, 162];

    /// <summary>
    /// Instance zones: raid/operation zones with a Titan boss (EncounterManager) and the matchmaking
    /// queue destinations (BaseController.GetZoneIdForQueue). One shard per party.
    /// </summary>
    public static readonly IReadOnlySet<uint> InstanceZones = new HashSet<uint>
    {
        // Raids & Operations
        833, 1022, 1051, 1069, 1089, 1093, 1163, 1173,
        // 20 Story Mission Zones (M01 - M20, M22)
        803, 864, 1003, 1007, 1008, 1099, 1100, 1101, 1102, 1104, 1106, 1113, 1114, 1117, 1134, 1151, 1154, 1155, 1171, 1181
    };

    private readonly Func<uint, ulong, IShard> _factory;
    private readonly ConcurrentDictionary<ShardKey, IShard> _shards = new();
    private readonly ConcurrentDictionary<IShard, DateTime> _emptySince = new();
    private readonly ConcurrentDictionary<IShard, CancellationTokenSource> _running = new();
    private readonly object _transferLock = new();
    private readonly ILogger _logger;
    private readonly bool _runShards;
    private CancellationToken _hostToken;
    private ulong _nextInstanceSerial;

    /// <param name="factory">Creates a shard for (zoneId, instanceSerial).</param>
    /// <param name="runShards">Start each new shard's tick thread (false in unit tests).</param>
    public ShardHost(Func<uint, ulong, IShard> factory, ILogger logger, bool runShards = true, CancellationToken hostToken = default)
    {
        _factory = factory;
        _logger = logger.ForContext<ShardHost>();
        _runShards = runShards;
        _hostToken = hostToken;
    }

    public event Action<IShard> ShardCreated;

    public event Action<IShard> ShardReleased;

    public IReadOnlyCollection<IShard> Shards => _shards.Values.ToList();

    public IEnumerable<INetworkPlayer> AllClients => _shards.Values.SelectMany(s => s.Clients.Values);

    public static bool IsInstanceZone(uint zoneId) => InstanceZones.Contains(zoneId) || Missions.MissionService.ZoneToMissionMap.ContainsKey(zoneId);

    /// <summary>Registers an already created shard (the startup shard) as the open-world host of its zone.</summary>
    public void Register(IShard shard)
    {
        ShareSocial(shard);
        _shards[new ShardKey(shard.ZoneId, 0)] = shard;
        ShardCreated?.Invoke(shard);
    }

    private IShard _socialOwner;

    /// <summary>Squads and friend lists are server-wide: every shard uses the first shard's services.</summary>
    private void ShareSocial(IShard shard)
    {
        if (_socialOwner == null)
        {
            _socialOwner = shard;
            return;
        }

        shard.ShareSocialServices(_socialOwner.Squads, _socialOwner.Friends, _socialOwner.Fabrication);
    }

    public void PreloadOpenWorld()
    {
        foreach (var zoneId in OpenWorldZones)
        {
            GetOrCreate(zoneId, 0);
        }
    }

    /// <summary>Party key for instance zones: the squad, or the player alone when not in a squad.</summary>
    public static ulong PartyKeyFor(INetworkPlayer player, uint zoneId)
    {
        if (!IsInstanceZone(zoneId))
        {
            return 0;
        }

        ulong squad = player?.CharacterEntity?.SquadId ?? 0;
        return squad != 0 ? squad : (0x8000_0000_0000_0000ul | (player?.CharacterId ?? 0));
    }

    public IShard GetOrCreate(uint zoneId, ulong partyKey)
    {
        var key = new ShardKey(zoneId, partyKey);
        if (_shards.TryGetValue(key, out var existing))
        {
            return existing;
        }

        lock (_shards)
        {
            if (_shards.TryGetValue(key, out existing))
            {
                return existing;
            }

            var shard = _factory(zoneId, Interlocked.Increment(ref _nextInstanceSerial));
            ShareSocial(shard);
            _shards[key] = shard;
            _logger.Information("ShardHost: created shard {InstanceId:x} for zone {ZoneId} (party {PartyKey:x})", shard.InstanceId, zoneId, partyKey);
            ShardCreated?.Invoke(shard);
            if (partyKey != 0 || IsInstanceZone(zoneId))
            {
                shard.EncounterMan?.SpawnInstanceBossIfNeeded(zoneId);
            }

            if (_runShards)
            {
                var cts = CancellationTokenSource.CreateLinkedTokenSource(_hostToken);
                _running[shard] = cts;
                shard.Run(cts.Token);
            }

            return shard;
        }
    }

    /// <summary>The shard <paramref name="player"/> belongs in for <paramref name="zoneId"/>.</summary>
    public IShard Resolve(INetworkPlayer player, uint zoneId) => GetOrCreate(zoneId, PartyKeyFor(player, zoneId));

    /// <summary>
    /// Moves <paramref name="player"/> to the shard hosting <paramref name="zoneId"/> for its party and returns it.
    /// No-op when the player already is there.
    /// </summary>
    public IShard Transfer(INetworkPlayer player, uint zoneId)
    {
        var target = Resolve(player, zoneId);
        lock (_transferLock)
        {
            var source = player.AssignedShard;
            if (ReferenceEquals(source, target))
            {
                return target;
            }

            // BUG-0144: an empty instance shard is kept for InstanceIdleTimeoutSeconds (reconnects find it again). A
            // party entering it for a new run after its boss was beaten found no boss at all (the shard's zone is
            // already active, so ActivateZone never respawns it) and the boss row could never complete. The first
            // player into an empty instance respawns the boss when its encounter is gone (no-op while it lives).
            if (target.Clients.Count == 0 && IsInstanceZone(target.ZoneId))
            {
                target.EncounterMan?.SpawnInstanceBossIfNeeded(target.ZoneId);
            }

            var missionState = source?.Missions?.ExportPlayerState(player.PlayerId);
            source?.DetachPlayer(player);
            player.ReassignShard(target);
            player.CharacterEntity?.RehomeTo(target);
            player.Inventory?.Rehome(target);
            target.AttachPlayer(player);
            if (missionState != null)
            {
                target.Missions?.ImportPlayerState(player.PlayerId, missionState);
            }

            _emptySince.TryRemove(target, out _);
            _logger.Information("ShardHost: moved character {CharacterId:x} from shard {From:x} (zone {FromZone}) to shard {To:x} (zone {ToZone})",
                player.CharacterId, source?.InstanceId ?? 0, source?.ZoneId ?? 0, target.InstanceId, target.ZoneId);
            return target;
        }
    }

    /// <summary>Stops instance shards that have been empty longer than <paramref name="idleTimeout"/>.</summary>
    public int ReleaseIdleInstances(DateTime now, TimeSpan idleTimeout)
    {
        int released = 0;
        foreach (var (key, shard) in _shards.ToArray())
        {
            if (key.PartyKey == 0)
            {
                continue; // open-world shards stay loaded
            }

            if (shard.Clients.Count > 0)
            {
                _emptySince.TryRemove(shard, out _);
                continue;
            }

            var since = _emptySince.GetOrAdd(shard, now);
            if (now - since < idleTimeout)
            {
                continue;
            }

            if (_shards.TryRemove(key, out _))
            {
                _emptySince.TryRemove(shard, out _);
                if (_running.TryRemove(shard, out var cts))
                {
                    cts.Cancel();
                    cts.Dispose();
                }

                _logger.Information("ShardHost: released idle instance shard {InstanceId:x} (zone {ZoneId})", shard.InstanceId, shard.ZoneId);
                ShardReleased?.Invoke(shard);
                shard.Dispose();
                released++;
            }
        }

        return released;
    }

    public void Dispose()
    {
        foreach (var cts in _running.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _running.Clear();
    }

    private readonly record struct ShardKey(uint ZoneId, ulong PartyKey);
}

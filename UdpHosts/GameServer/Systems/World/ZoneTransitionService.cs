using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Matrix;
using GameServer.Data;
using GameServer.Test;
using Serilog;

namespace GameServer.Systems.World;

public class ZoneTransitionService
{
    private const long DefaultCooldownMs = 5000;
    private readonly ILogger _logger = Log.ForContext<ZoneTransitionService>();
    private readonly IShard _shard;
    private readonly ConcurrentDictionary<uint, List<ZoneBorderTransition>> _transitionsBySource = new();
    private readonly ConcurrentDictionary<ulong, long> _playerCooldowns = new();

    public ZoneTransitionService(IShard shard)
    {
        _shard = shard;
        RegisterDefaultTransitions();
    }

    public event Action<IPlayer, ZoneBorderTransition> PlayerTransitioned;

    public void RegisterTransition(ZoneBorderTransition transition)
    {
        _transitionsBySource.AddOrUpdate(
            transition.SourceZoneId,
            _ => [transition],
            (_, list) =>
            {
                lock (list)
                {
                    list.RemoveAll(t => t.Id == transition.Id);
                    list.Add(transition);
                }

                return list;
            });

        _logger.Information("Registered zone transition: {Name} (Zone {Source} -> {Target})", transition.Name, transition.SourceZoneId, transition.TargetZoneId);
    }

    public IReadOnlyList<ZoneBorderTransition> GetTransitions(uint zoneId)
    {
        if (_transitionsBySource.TryGetValue(zoneId, out var list))
        {
            lock (list)
            {
                return list.ToList();
            }
        }

        return Array.Empty<ZoneBorderTransition>();
    }

    public ZoneBorderTransition CheckTransition(uint currentZoneId, Vector3 playerPosition)
    {
        if (!_transitionsBySource.TryGetValue(currentZoneId, out var list))
        {
            return null;
        }

        lock (list)
        {
            foreach (var transition in list)
            {
                float distance = Vector3.Distance(playerPosition, transition.TriggerCenter);
                if (distance <= transition.TriggerRadius)
                {
                    return transition;
                }
            }
        }

        return null;
    }

    public bool ProcessPlayerMovement(IPlayer player, Vector3 position)
    {
        if (player == null || player.CurrentZone == null)
        {
            return false;
        }

        long now = (long)_shard.CurrentTimeLong;
        if (_playerCooldowns.TryGetValue(player.PlayerId, out long nextAllowedTime) && now < nextAllowedTime)
        {
            return false;
        }

        var transition = CheckTransition(player.CurrentZone.ID, position);
        if (transition == null)
        {
            return false;
        }

        _playerCooldowns[player.PlayerId] = now + DefaultCooldownMs;
        return TryTransitionPlayer(player, transition);
    }

    public bool TryTransitionPlayer(IPlayer player, ZoneBorderTransition transition)
    {
        if (player == null || transition == null)
        {
            return false;
        }

        return TryTransitionPlayer(player, transition.TargetZoneId, transition.TargetOutpostId, transition.TargetSpawnPosition, transition);
    }

    public bool TryTransitionPlayer(IPlayer player, uint targetZoneId, uint targetOutpostId = 0, Vector3? targetPosition = null, ZoneBorderTransition transition = null)
    {
        if (player == null)
        {
            return false;
        }

        var targetZone = DataUtils.GetZone(targetZoneId);
        if (targetZone == null)
        {
            _logger.Warning("Target zone {ZoneId} not found for player transition", targetZoneId);
            return false;
        }

        // Direct/arcporter requests omit an outpost. Use the existing arrival
        // hub rather than the default POI, which can be a return-portal trigger.
        if (targetOutpostId == 0)
        {
            targetOutpostId = targetZone.DefaultOutpostId;
        }

        _logger.Information(
            "Transitioning player {PlayerId} from zone {CurrentZone} to {TargetZone} (Outpost {Outpost})",
            player.PlayerId,
            player.CurrentZone?.ID,
            targetZoneId,
            targetOutpostId);

        if (player is INetworkClient networkClient)
        {
            NetworkPlayer.BeginExitZone(networkClient);
        }

        player.EnterZone(targetZone, targetOutpostId);

        if (targetPosition.HasValue && player.CharacterEntity != null)
        {
            player.CharacterEntity.SetPosition(targetPosition.Value);
        }

        PlayerTransitioned?.Invoke(player, transition ?? new ZoneBorderTransition(0, "DirectWarp", player.CurrentZone?.ID ?? 0, targetZoneId, Vector3.Zero, 0, targetOutpostId, targetPosition));
        return true;
    }

    private void RegisterDefaultTransitions()
    {
        // 1. New Eden (448) -> Sertao (1030) Trans-Hub South Gate
        RegisterTransition(new ZoneBorderTransition(
            Id: 1,
            Name: "New Eden to Sertao Gateway",
            SourceZoneId: 448,
            TargetZoneId: 1030,
            TriggerCenter: new Vector3(500.0f, 1500.0f, 200.0f),
            TriggerRadius: 30.0f,

            // PIN RECONSTRUCTION FIX (BUG-0072): was 0, which left EnterZone with no spawn point for
            // the target zone and dropped the player at a hardcoded New Eden coordinate. 55 is
            // Dredge Hub, Sertao's arrival hub.
            TargetOutpostId: 55));

        // 2. Sertao (1030) -> New Eden (448) North Gate
        RegisterTransition(new ZoneBorderTransition(
            Id: 2,
            Name: "Sertao to New Eden Gateway",
            SourceZoneId: 1030,
            TargetZoneId: 448,
            TriggerCenter: new Vector3(524.82f, -1110.16f, 773.0f),
            TriggerRadius: 30.0f,
            TargetOutpostId: 17));

        // 3. New Eden (448) -> Diamond Head (162) Dropship Pad
        RegisterTransition(new ZoneBorderTransition(
            Id: 3,
            Name: "New Eden to Diamond Head Dropship",
            SourceZoneId: 448,
            TargetZoneId: 162,
            TriggerCenter: new Vector3(-532.0f, -469.0f, 473.0f),
            TriggerRadius: 25.0f,

            // PIN RECONSTRUCTION FIX (BUG-0072): was 0. Diamond Head's terrain sits ~350m below New
            // Eden's, so falling through to the hardcoded New Eden fallback spawn put the arriving
            // player high above (and outside) the map - the transition "worked" and still looked
            // broken. 72 is FOB Zephyr, Diamond Head's arrival hub, and is far enough from the
            // return trigger at (-718, 736, 103) that arriving cannot immediately re-trigger it.
            TargetOutpostId: 72));

        // 4. Diamond Head (162) -> New Eden (448) Return Dropship
        RegisterTransition(new ZoneBorderTransition(
            Id: 4,
            Name: "Diamond Head to New Eden Dropship",
            SourceZoneId: 162,
            TargetZoneId: 448,
            TriggerCenter: new Vector3(-718.07f, 735.62f, 103.0f),
            TriggerRadius: 25.0f,
            TargetOutpostId: 17));
    }
}

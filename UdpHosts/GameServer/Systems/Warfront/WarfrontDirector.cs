#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using GameServer.Entities.Character;
using GameServer.Entities.Outpost;
using GameServer.Enums;
using Serilog;

namespace GameServer.Systems.Warfront;

public class WarfrontDirector : IWarfrontDirector
{
    private static readonly ILogger Logger = Log.ForContext<WarfrontDirector>();
    private static readonly Random Rng = new();

    private const uint DefaultChosenMonsterId = 1196; // Chosen Fiend / Trooper
    private const uint DefenseDurationMs = 180_000;   // 3 minutes
    private const ulong IncursionIntervalMs = 900_000; // 15 minutes
    private const float IncursionSpawnRadius = 30f;
    private const float RewardProximityRadius = 150f;

    private readonly IShard _shard;
    private readonly ConcurrentDictionary<uint, WarfrontIncursion> _activeIncursions = new();
    private ulong _nextIncursionCheckAt;

    public WarfrontDirector(IShard shard)
    {
        _shard = shard;
    }

    public IReadOnlyDictionary<uint, WarfrontIncursion> GetActiveIncursions() => _activeIncursions;

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        if (_nextIncursionCheckAt == 0)
        {
            _nextIncursionCheckAt = currentTime + IncursionIntervalMs; // First check after full interval (15 min)
        }
        else if (currentTime >= _nextIncursionCheckAt)
        {
            _nextIncursionCheckAt = currentTime + IncursionIntervalMs;
            TriggerRandomIncursion();
        }

        foreach (var incursion in _activeIncursions.Values.ToList())
        {
            if (incursion.Phase == IncursionPhase.UnderAttack)
            {
                // 1. Filter out defeated invaders
                incursion.InvaderEntityIds.RemoveAll(id => !_shard.Entities.ContainsKey(id));

                // 2. Update attack progress bar
                float elapsed = currentTime > incursion.StartedAt ? (currentTime - incursion.StartedAt) : 0;
                float progress = Math.Clamp(elapsed / DefenseDurationMs, 0f, 1f);
                incursion.Outpost.Outpost_ObserverView.ProgressProp = progress;
                _shard.EntityMan?.FlushChanges(incursion.Outpost);

                // 3. Check for defense victory
                if (incursion.InvaderEntityIds.Count == 0)
                {
                    Logger.Information("WarfrontDirector: Outpost {OutpostId} defended successfully against Chosen incursion", incursion.OutpostId);
                    incursion.Phase = IncursionPhase.Idle;
                    incursion.Outpost.Outpost_ObserverView.UnderAttackProp = 0;
                    incursion.Outpost.Outpost_ObserverView.ProgressProp = 0f;
                    incursion.Outpost.Outpost_ObserverView.FactionIdProp = 1; // Accord
                    _shard.EntityMan?.FlushChanges(incursion.Outpost);

                    RewardNearbyPlayers(incursion.Outpost.Position, 2500, 500, 0);
                    _activeIncursions.TryRemove(incursion.OutpostId, out _);
                }
                // 4. Check for defense failure (timeout)
                else if (currentTime >= incursion.DefenseExpiresAt)
                {
                    Logger.Warning("WarfrontDirector: Outpost {OutpostId} was OVERRUN and captured by the Chosen!", incursion.OutpostId);
                    incursion.Phase = IncursionPhase.CapturedByChosen;
                    incursion.Outpost.Outpost_ObserverView.UnderAttackProp = 0;
                    incursion.Outpost.Outpost_ObserverView.ProgressProp = 1f;
                    incursion.Outpost.Outpost_ObserverView.FactionIdProp = 2; // Chosen
                    _shard.EntityMan?.FlushChanges(incursion.Outpost);

                    // Surviving invaders become outpost garrison
                    incursion.GarrisonEntityIds.AddRange(incursion.InvaderEntityIds);
                    incursion.InvaderEntityIds.Clear();

                    foreach (var id in incursion.GarrisonEntityIds)
                    {
                        _shard.AI?.IssueOrder(id, new DefendPointOrder(incursion.Outpost.Position, IncursionSpawnRadius));
                    }
                }
            }
            else if (incursion.Phase == IncursionPhase.CapturedByChosen)
            {
                // Check if players eliminated the Chosen garrison to recapture
                incursion.GarrisonEntityIds.RemoveAll(id => !_shard.Entities.ContainsKey(id));

                if (incursion.GarrisonEntityIds.Count == 0)
                {
                    Logger.Information("WarfrontDirector: Outpost {OutpostId} LIBERATED by Accord players from Chosen occupation!", incursion.OutpostId);
                    incursion.Phase = IncursionPhase.Recaptured;
                    incursion.Outpost.Outpost_ObserverView.UnderAttackProp = 0;
                    incursion.Outpost.Outpost_ObserverView.ProgressProp = 0f;
                    incursion.Outpost.Outpost_ObserverView.FactionIdProp = 1; // Accord
                    _shard.EntityMan?.FlushChanges(incursion.Outpost);

                    RewardNearbyPlayers(incursion.Outpost.Position, 5000, 1000, 5);
                    _activeIncursions.TryRemove(incursion.OutpostId, out _);
                }
            }
        }
    }

    public bool TriggerIncursion(uint outpostId)
    {
        if (!_shard.Outposts.TryGetValue(_shard.ZoneId, out var zoneOutposts) ||
            !zoneOutposts.TryGetValue(outpostId, out var outpost))
        {
            Logger.Warning("WarfrontDirector: Cannot trigger incursion for outpost {OutpostId}: not found in zone {ZoneId}", outpostId, _shard.ZoneId);
            return false;
        }

        if (_activeIncursions.ContainsKey(outpostId))
        {
            Logger.Warning("WarfrontDirector: Outpost {OutpostId} already has an active incursion", outpostId);
            return false;
        }

        var incursion = new WarfrontIncursion
        {
            OutpostId = outpostId,
            Outpost = outpost,
            Phase = IncursionPhase.UnderAttack,
            StartedAt = _shard.CurrentTimeLong,
            DefenseExpiresAt = _shard.CurrentTimeLong + DefenseDurationMs
        };

        outpost.Outpost_ObserverView.UnderAttackProp = 1;
        outpost.Outpost_ObserverView.ProgressProp = 0f;
        _shard.EntityMan?.FlushChanges(outpost);

        // Spawn Chosen incursion strike team around outpost perimeter
        const int invaderCount = 4;
        for (int i = 0; i < invaderCount; i++)
        {
            var angle = (float)(i * (Math.PI * 2.0 / invaderCount));
            var offset = new Vector3(MathF.Cos(angle) * IncursionSpawnRadius, MathF.Sin(angle) * IncursionSpawnRadius, 0.5f);
            var spawnPos = outpost.Position + offset;
            var ground = _shard.Physics?.GetGroundHeight(spawnPos);
            if (ground.HasValue)
            {
                spawnPos.Z = ground.Value + 0.5f;
            }

            var invader = _shard.EntityMan?.SpawnCharacter(DefaultChosenMonsterId, spawnPos);
            if (invader != null)
            {
                incursion.InvaderEntityIds.Add(invader.EntityId);
                _shard.AI?.IssueOrder(invader.EntityId, new AttackEntityOrder(outpost.EntityId));
            }
        }

        _activeIncursions[outpostId] = incursion;
        Logger.Information("WarfrontDirector: Launched Chosen incursion at outpost {OutpostId} ({Name}) with {Count} invaders",
            outpostId, outpost.Outpost_ObserverView.OutpostNameProp, incursion.InvaderEntityIds.Count);

        return true;
    }

    public bool TriggerRandomIncursion()
    {
        if (!_shard.Outposts.TryGetValue(_shard.ZoneId, out var zoneOutposts) || zoneOutposts.Count == 0)
        {
            return false;
        }

        var candidates = zoneOutposts
            .Where(kvp => kvp.Key != 23 && !kvp.Value.IsCapturedByHostiles && !_activeIncursions.ContainsKey(kvp.Key))
            .ToList();

        if (candidates.Count == 0)
        {
            return false;
        }

        var selected = candidates[Rng.Next(candidates.Count)];
        return TriggerIncursion(selected.Key);
    }

    public bool RecaptureOutpost(uint outpostId)
    {
        if (!_shard.Outposts.TryGetValue(_shard.ZoneId, out var zoneOutposts) ||
            !zoneOutposts.TryGetValue(outpostId, out var outpost))
        {
            return false;
        }

        if (_activeIncursions.TryGetValue(outpostId, out var incursion))
        {
            foreach (var id in incursion.InvaderEntityIds.Concat(incursion.GarrisonEntityIds))
            {
                _shard.EntityMan?.Remove(id);
            }

            _activeIncursions.TryRemove(outpostId, out _);
        }

        outpost.Outpost_ObserverView.UnderAttackProp = 0;
        outpost.Outpost_ObserverView.ProgressProp = 0f;
        outpost.Outpost_ObserverView.FactionIdProp = 1; // Accord
        _shard.EntityMan?.FlushChanges(outpost);

        Logger.Information("WarfrontDirector: Force recaptured outpost {OutpostId} ({Name}) for Accord",
            outpostId, outpost.Outpost_ObserverView.OutpostNameProp);

        return true;
    }

    private void RewardNearbyPlayers(Vector3 location, uint xp, uint crystite, uint amp)
    {
        foreach (var client in _shard.Clients.Values)
        {
            if (client.CharacterEntity != null &&
                Vector3.Distance(client.CharacterEntity.Position, location) <= RewardProximityRadius)
            {
                client.CharacterEntity.AddExperience(xp, rewardType: (byte)XpRewardType.FromEncounter);
                if (crystite > 0)
                {
                    client.Inventory?.AddItemOrResource(10, crystite);
                }
                if (amp > 0)
                {
                    client.Inventory?.AddItemOrResource(80404, amp); // AMP
                }
            }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;

namespace GameServer.Systems.Missions;

public partial class MissionService
{
    private readonly ConcurrentDictionary<(ulong PlayerId, uint MissionId), MissionCheckpointRecord> _pendingCheckpoints = new();
    private readonly ConcurrentDictionary<ulong, (INetworkPlayer Player, CharacterEntity Character, uint ZoneId)> _pendingInstanceArrivals = new();
    private readonly ConcurrentDictionary<ulong, (INetworkPlayer Player, CharacterEntity Character)> _checkpointPreparedPlayers = new();
    private readonly ConcurrentDictionary<ulong, (INetworkPlayer Player, CharacterEntity Character, ConcurrentDictionary<uint, PlayerMissionState> Missions)> _checkpointOwners = new();
    [ThreadStatic] private static bool _restoringCheckpointBatch;

    private bool OwnsCheckpointPlayer(INetworkPlayer player) =>
        ReferenceEquals(player.AssignedShard, _shard) && ReferenceEquals(player.CharacterEntity?.Shard, _shard) &&
        ReferenceEquals(_shard.Missions, this) && _shard.Clients.Values.Any(current => ReferenceEquals(current, player));

    private bool OwnsCheckpointLifetime(INetworkPlayer player, CharacterEntity character) =>
        character != null && ReferenceEquals(player.CharacterEntity, character) && OwnsCheckpointPlayer(player);

    private bool IsCheckpointPrepared(INetworkPlayer player) =>
        _checkpointPreparedPlayers.TryGetValue(player.PlayerId, out var prepared) &&
        ReferenceEquals(prepared.Player, player) && ReferenceEquals(prepared.Character, player.CharacterEntity);

    private void RecordCheckpointOwner(INetworkPlayer player)
    {
        if (OwnsCheckpointPlayer(player) && _playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            _checkpointOwners[player.PlayerId] = (player, player.CharacterEntity, missions);
        }
    }

    private static bool RemoveMatchingCheckpointToken<T>(ConcurrentDictionary<ulong, T> records, ulong playerId, Func<T, bool> matches)
    {
        return records.TryGetValue(playerId, out var record) && matches(record) &&
            records.TryRemove(new KeyValuePair<ulong, T>(playerId, record));
    }

    private void ClearCheckpointLifetime(INetworkPlayer player, CharacterEntity character)
    {
        RemoveMatchingCheckpointToken(_pendingInstanceArrivals, player.PlayerId,
            record => ReferenceEquals(record.Player, player) && ReferenceEquals(record.Character, character));
        RemoveMatchingCheckpointToken(_checkpointPreparedPlayers, player.PlayerId,
            record => ReferenceEquals(record.Player, player) && ReferenceEquals(record.Character, character));
        RemoveMatchingCheckpointToken(_pendingReturnArrivals, player.PlayerId,
            record => ReferenceEquals(record.Player, player) && ReferenceEquals(record.Character, character));
        RemoveMatchingCheckpointToken(_returnRewardReadyPlayers, player.PlayerId,
            record => ReferenceEquals(record.Player, player) && ReferenceEquals(record.Character, character));
        RemoveMatchingCheckpointToken(_returnRewardReadinessRequired, player.PlayerId, record => ReferenceEquals(record, player));
    }

    private bool OwnsInstanceArrival(INetworkPlayer player, uint zoneId) =>
        OwnsCheckpointPlayer(player) && _shard.ZoneId == zoneId && player.CurrentZone?.ID == zoneId;

    private bool DeferFreshInstanceArrival(INetworkPlayer player, uint zoneId)
    {
        if (IsCheckpointPrepared(player) ||
            (_playerMissions.TryGetValue(player.PlayerId, out var missions) && missions.Values.Any(m =>
                m.Status == 2 && SDBInterface.GetMission(m.MissionId)?.Frequency != 3)))
        {
            return false;
        }

        // EnterZone precedes inventory hydration and the checkpoint restore in EnterZoneAck.
        // Do not activate a blank mission or queue a whole-list replacement at this boundary.
        _pendingInstanceArrivals[player.PlayerId] = (player, player.CharacterEntity, zoneId);
        return true;
    }

    private void ApplyPendingInstanceArrivalAfterRestore(INetworkPlayer player)
    {
        if (OwnsCheckpointPlayer(player))
        {
            _checkpointPreparedPlayers[player.PlayerId] = (player, player.CharacterEntity);
        }

        if (!_pendingInstanceArrivals.TryGetValue(player.PlayerId, out var arrival) ||
            !ReferenceEquals(arrival.Player, player) || !ReferenceEquals(arrival.Character, player.CharacterEntity) ||
            !OwnsInstanceArrival(player, arrival.ZoneId) || !ZoneToMissionMap.TryGetValue(arrival.ZoneId, out var missionId) ||
            !_pendingInstanceArrivals.TryRemove(new KeyValuePair<ulong, (INetworkPlayer Player, CharacterEntity Character, uint ZoneId)>(player.PlayerId, arrival)))
        {
            return;
        }

        ApplyMappedInstanceArrival(player, missionId);
    }

    private static string MissionSchemaFingerprint(uint missionId)
    {
        var definition = SDBInterface.GetMissionObjectives(missionId).OrderBy(o => o.Order).ThenBy(o => o.WaypointId)
            .Select(o => new { o.Order, o.WaypointId, o.Name, o.Description, o.HasUiPopup, o.ShowSINTrail }).ToList();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(definition))));
    }

    private void PersistMissionCheckpoints(INetworkPlayer player, bool recordOwner = true)
    {
        if (_restoringCheckpointBatch || player?.CharacterEntity == null) return;
        if (recordOwner) RecordCheckpointOwner(player);
        var states = _playerMissions.TryGetValue(player.PlayerId, out var missions)
            ? missions.Values.Where(m => m.Status == 2 && SDBInterface.GetMission(m.MissionId)?.Frequency != 3)
                .Select(m => new MissionCheckpointRecord
                {
                    MissionId = m.MissionId,
                    SchemaFingerprint = MissionSchemaFingerprint(m.MissionId),
                    CurrentStageOrder = m.CurrentStageOrder,
                    InstanceEncounterWon = HasVerifiedReturnVictory(m),
                    InstanceEncounterVictoryVersion = HasVerifiedReturnVictory(m) ? CurrentInstanceEncounterVictoryVersion : 0,
                    Objectives = m.Objectives.Values.OrderBy(o => o.ObjectiveIdx).Select(o => new MissionObjectiveCheckpointRecord
                    {
                        ObjectiveIdx = o.ObjectiveIdx, Order = o.Order, WaypointId = o.WaypointId,
                        Status = o.Status, CurrentCount = o.CurrentCount, TargetCount = o.TargetCount,
                    }).ToList(),
                }).ToList()
            : new List<MissionCheckpointRecord>();
        _ = LocalCharacterPersistence.QueueMissionCheckpoint(player.CharacterId, player.CharacterEntity.ActiveMissionId,
            states, player.CharacterEntity.CompletedMissions);
    }

    private bool PrepareMissionCheckpointRestore(INetworkPlayer player, CharacterEntity character)
    {
        if (!OwnsCheckpointLifetime(player, character)) return false;
        if (IsCheckpointPrepared(player)) return true;

        // Round 25 (dungeon.matrix RECONNECT 815/3): a shard that already holds an active mission in memory (the golden
        // path mission of the open world) used to skip the disk entirely, so a story mission that had migrated to an
        // instance shard was lost when the client reconnected into the open world. Missions already in memory stay
        // authoritative; active missions saved on disk and missing here are restored next to them.
        var inMemory = _playerMissions.TryGetValue(player.PlayerId, out var present)
            ? present.Keys.ToHashSet()
            : new HashSet<uint>();
        var hasActiveInMemory = present != null && present.Values.Any(m => m.Status == 2 && SDBInterface.GetMission(m.MissionId)?.Frequency != 3);

        // A reconnect can arrive while the old session's asynchronous disk writer is still draining.
        // This one login boundary waits; ordinary gameplay progress never waits on disk I/O.
        if (!LocalCharacterPersistence.FlushMissionWritesAsync(player.CharacterId).GetAwaiter().GetResult())
            Logger.Error("Mission checkpoint writes failed before reconnect for character {Guid}; loading last durable state", player.CharacterId);
        if (!OwnsCheckpointLifetime(player, character)) return false;
        var saved = LocalCharacterPersistence.LoadCharacter(player.CharacterId);
        if (!OwnsCheckpointLifetime(player, character)) return false;
        if (saved != null)
        {
            if (!hasActiveInMemory || !inMemory.Contains(saved.ActiveMissionId))
            {
                character.ActiveMissionId = saved.ActiveMissionId;
            }

            character.CompletedMissions.UnionWith(saved.CompletedMissions);
        }
        if (saved?.ActiveMissionStates == null || saved.ActiveMissionStates.Count == 0) return true;
        // Round 26 (BUG-0140): a completed mission that is being replayed (repeatable story instances, frequency 2) has an
        // active checkpoint too; skipping every completed mission lost a replay's progress on each reconnect.
        var candidates = saved.ActiveMissionStates.Where(c => c != null && c.MissionId != 0 && !inMemory.Contains(c.MissionId) &&
            SDBInterface.GetMission(c.MissionId) is { Frequency: not 3 } m &&
            (!character.CompletedMissions.Contains(c.MissionId) || m.Frequency == 2)).ToList();
        if (candidates.Count == 0) return true;
        _restoringCheckpointBatch = true;
        try
        {
            foreach (var checkpoint in candidates.OrderByDescending(c => c.MissionId == saved.ActiveMissionId))
            {
                if (!OwnsCheckpointLifetime(player, character)) return false;
                _pendingCheckpoints[(player.PlayerId, checkpoint.MissionId)] = checkpoint;
                if (checkpoint.MissionId == saved.ActiveMissionId) ActivateMission(player, checkpoint.MissionId);
                else ActivateSecondaryMission(player, checkpoint.MissionId);
            }
        }
        finally
        {
            _restoringCheckpointBatch = false;
            if (OwnsCheckpointLifetime(player, character)) PersistMissionCheckpoints(player);
        }
        return OwnsCheckpointLifetime(player, character);
    }

    private bool ApplyPendingCheckpoint(INetworkPlayer player, PlayerMissionState state)
    {
        if (!_pendingCheckpoints.TryRemove((player.PlayerId, state.MissionId), out var saved)) return false;
        if (saved.Version != 1 || saved.SchemaFingerprint != MissionSchemaFingerprint(state.MissionId) ||
            saved.Objectives == null || saved.Objectives.Count != state.Objectives.Count ||
            saved.Objectives.Any(o => o == null) ||
            saved.Objectives.Select(o => o.ObjectiveIdx).Distinct().Count() != state.Objectives.Count)
        {
            Logger.Warning("Discarding incompatible checkpoint for mission {MissionId}, character {Guid}", state.MissionId, player.CharacterId);
            return false;
        }

        foreach (var checkpoint in saved.Objectives)
        {
            if (!state.Objectives.TryGetValue(checkpoint.ObjectiveIdx, out var definition) ||
                checkpoint.Order != definition.Order || checkpoint.WaypointId != definition.WaypointId ||
                checkpoint.TargetCount == 0 || checkpoint.Status > 2 ||
                (checkpoint.Status == 2) != (checkpoint.CurrentCount >= checkpoint.TargetCount) ||
                (checkpoint.Status == 0 && checkpoint.CurrentCount != 0)) return false;
        }

        var unfinished = saved.Objectives.Where(o => o.Status != 2).ToList();
        if (unfinished.Count == 0) return false; // Never replay completion rewards while restoring a disk checkpoint.
        var stage = unfinished.Min(o => o.Order);
        if (stage != saved.CurrentStageOrder || saved.Objectives.Any(o =>
            (o.Order == stage && o.Status == 0) || (o.Order > stage && o.Status != 0))) return false;

        var definitions = SDBInterface.GetMissionObjectives(state.MissionId).OrderBy(o => o.Order).ThenBy(o => o.WaypointId).ToList();
        foreach (var checkpoint in saved.Objectives)
        {
            var obj = state.Objectives[checkpoint.ObjectiveIdx];
            obj.Status = checkpoint.Status;
            obj.CurrentCount = checkpoint.CurrentCount;
            obj.TargetCount = checkpoint.TargetCount;
            obj.Percentage = Math.Clamp((float)obj.CurrentCount / obj.TargetCount, 0f, 1f);
            var definition = definitions.Count > 0 ? definitions[(int)checkpoint.ObjectiveIdx - 1] : null;
            obj.Title = FormatObjectiveString(definition?.Name ?? obj.Title, obj.CurrentCount, obj.TargetCount);
            obj.Description = FormatObjectiveString(definition?.Description ?? obj.Description, obj.CurrentCount, obj.TargetCount);
            obj.ProgressText = obj.TargetCount > 1 ? $"{obj.CurrentCount}/{obj.TargetCount}" :
                !string.IsNullOrWhiteSpace(obj.Description) ? obj.Description : obj.Title;
        }

        state.CurrentStageOrder = stage;
        state.InstanceEncounterWon = saved.InstanceEncounterWon;
        state.InstanceEncounterVictoryVersion = saved.InstanceEncounterVictoryVersion;
        if (!HasVerifiedReturnVictory(state))
        {
            if (saved.InstanceEncounterWon)
            {
                Logger.Warning("Discarding unverified encounter victory gate for mission {MissionId}, proof version {ProofVersion}; objective checkpoint retained", state.MissionId, saved.InstanceEncounterVictoryVersion);
            }

            state.InstanceEncounterWon = false;
            state.InstanceEncounterVictoryVersion = 0;
        }
        else
        {
            // Restore authority now; grant its return reward only after the native cache Ready boundary.
            _returnRewardReadinessRequired[player.PlayerId] = player;
        }

        Logger.Information("Restored mission {MissionId} stage {Stage} with {Count} objective checkpoints for character {Guid}",
            state.MissionId, stage, saved.Objectives.Count, player.CharacterId);
        return true;
    }
}

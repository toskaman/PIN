using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Generic;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.Missions;

public class MissionService : IMissionService
{
    private const int MaxBatchSize = 250;
    private static readonly ILogger Logger = Log.ForContext<MissionService>();

    private readonly IShard _shard;
    private readonly ConcurrentDictionary<ulong, ConcurrentDictionary<uint, PlayerMissionState>> _playerMissions = new();

    public MissionService(IShard shard, IEventBus eventBus)
    {
        _shard = shard;
        eventBus.Subscribe<CharacterDiedEvent>(OnCharacterDied);
        _shard.PlayerDisconnected += OnPlayerDisconnected;
    }

    public bool ActivateMission(INetworkPlayer player, uint missionId)
    {
        if (player == null)
        {
            return false;
        }

        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();

        var mission = SDBInterface.GetMission(missionId);
        if (mission == null)
        {
            Logger.Warning("Player 0x{PlayerId:X16} attempted to activate unknown mission {MissionId}", player.PlayerId, missionId);
            controller.SendMissionActivationAck(player, entityTargetId, missionId, success: 0, reason: 1);
            return false;
        }

        var missions = _playerMissions.GetOrAdd(player.PlayerId, _ => new ConcurrentDictionary<uint, PlayerMissionState>());
        if (missions.TryGetValue(missionId, out var existingState))
        {
            if (existingState.Status == 2)
            {
                Logger.Debug("Player 0x{PlayerId:X16} already engaged in mission {MissionId}", player.PlayerId, missionId);
                return true;
            }
        }

        var state = new PlayerMissionState
        {
            MissionId = missionId,
            Status = 2
        };

        var objectives = SDBInterface.GetMissionObjectives(missionId);
        if (objectives.Count > 0)
        {
            uint idx = 1;
            foreach (var obj in objectives.OrderBy(o => o.Order))
            {
                var progress = new ObjectiveProgress
                {
                    ObjectiveIdx = idx,
                    WaypointId = obj.WaypointId,
                    Title = obj.Name ?? string.Empty,
                    ProgressText = string.Empty,
                    Status = 1,
                    Percentage = 0.0f,
                    CurrentCount = 0,
                    TargetCount = 1
                };
                state.Objectives[idx] = progress;
                idx++;
            }
        }
        else
        {
            var progress = new ObjectiveProgress
            {
                ObjectiveIdx = 1,
                Title = "Complete Objective",
                ProgressText = string.Empty,
                Status = 1,
                Percentage = 0.0f,
                CurrentCount = 0,
                TargetCount = 1
            };
            state.Objectives[1] = progress;
        }

        missions[missionId] = state;

        Logger.Information("Player 0x{PlayerId:X16} activated mission {MissionId} ({ObjectiveCount} objectives)", player.PlayerId, missionId, state.Objectives.Count);

        controller.SendMissionActivationAck(player, entityTargetId, missionId, success: 1, reason: 0);
        controller.SendMissionStatusChanged(player, entityTargetId, missionId, status: 2);

        foreach (var obj in state.Objectives.Values.OrderBy(o => o.ObjectiveIdx))
        {
            controller.SendMissionObjectiveUpdated(player, entityTargetId, missionId, obj.ObjectiveIdx, obj.Title, obj.ProgressText, obj.Status, obj.Percentage);
        }

        return true;
    }

    public bool UpdateObjectiveProgress(INetworkPlayer player, uint missionId, uint objectiveIdx, uint currentCount, uint targetCount)
    {
        if (player == null)
        {
            return false;
        }

        if (!_playerMissions.TryGetValue(player.PlayerId, out var missions) || !missions.TryGetValue(missionId, out var state))
        {
            return false;
        }

        if (!state.Objectives.TryGetValue(objectiveIdx, out var obj))
        {
            return false;
        }

        obj.CurrentCount = currentCount;
        obj.TargetCount = targetCount > 0 ? targetCount : 1;
        obj.Percentage = Math.Clamp((float)obj.CurrentCount / obj.TargetCount, 0.0f, 1.0f);
        obj.ProgressText = obj.TargetCount > 1 ? $"{obj.CurrentCount}/{obj.TargetCount}" : string.Empty;
        obj.Status = obj.CurrentCount >= obj.TargetCount ? (byte)2 : (byte)1;

        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();
        controller.SendMissionObjectiveUpdated(player, entityTargetId, missionId, objectiveIdx, obj.Title, obj.ProgressText, obj.Status, obj.Percentage);

        if (state.Objectives.Values.All(o => o.Status == 2))
        {
            CompleteMission(player, missionId);
        }

        return true;
    }

    public bool AdvanceObjective(INetworkPlayer player, uint missionId, uint objectiveIdx, uint amount = 1)
    {
        if (player == null)
        {
            return false;
        }

        if (!_playerMissions.TryGetValue(player.PlayerId, out var missions) || !missions.TryGetValue(missionId, out var state))
        {
            return false;
        }

        if (!state.Objectives.TryGetValue(objectiveIdx, out var obj))
        {
            return false;
        }

        return UpdateObjectiveProgress(player, missionId, objectiveIdx, obj.CurrentCount + amount, obj.TargetCount);
    }

    public bool CompleteObjective(INetworkPlayer player, uint missionId, uint objectiveIdx)
    {
        if (player == null)
        {
            return false;
        }

        if (!_playerMissions.TryGetValue(player.PlayerId, out var missions) || !missions.TryGetValue(missionId, out var state))
        {
            return false;
        }

        if (!state.Objectives.TryGetValue(objectiveIdx, out var obj))
        {
            return false;
        }

        return UpdateObjectiveProgress(player, missionId, objectiveIdx, obj.TargetCount, obj.TargetCount);
    }

    public bool CompleteMission(INetworkPlayer player, uint missionId)
    {
        if (player == null)
        {
            return false;
        }

        if (!_playerMissions.TryGetValue(player.PlayerId, out var missions) || !missions.TryGetValue(missionId, out var state))
        {
            return false;
        }

        if (state.Status == 3)
        {
            return true;
        }

        state.Status = 3;
        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();
        controller.SendMissionStatusChanged(player, entityTargetId, missionId, status: 3);

        var rewards = SDBInterface.GetMissionRewards(missionId);
        if (rewards.Count > 0)
        {
            foreach (var r in rewards)
            {
                Logger.Information("Player 0x{PlayerId:X16} rewarded {Quantity}x Item {ItemId} for Mission {MissionId}", player.PlayerId, r.Quantity, r.ItemId, missionId);
            }
        }

        Logger.Information("Player 0x{PlayerId:X16} completed Mission {MissionId}", player.PlayerId, missionId);
        return true;
    }

    public bool AbortMission(INetworkPlayer player, uint missionId)
    {
        if (player == null)
        {
            return false;
        }

        if (!_playerMissions.TryGetValue(player.PlayerId, out var missions) || !missions.TryRemove(missionId, out var state))
        {
            return false;
        }

        state.Status = 0;
        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();
        controller.SendMissionStatusChanged(player, entityTargetId, missionId, status: 0);

        Logger.Information("Player 0x{PlayerId:X16} aborted Mission {MissionId}", player.PlayerId, missionId);
        return true;
    }

    public void HandleRequestMissionAvailability(INetworkPlayer player, ulong unk1, uint unk2)
    {
        if (player == null)
        {
            return;
        }

        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();

        var missions = SDBInterface.GetMissions().Where(m => m.IsAchievement == 0).ToList();
        if (missions.Count > 0)
        {
            var dataList = missions.Select(m => new MissionsAvailableData
            {
                MissionId = m.Id,
                MissionAvailability = 1
            }).ToList();

            foreach (var chunk in dataList.Chunk(MaxBatchSize))
            {
                controller.SendMissionsAvailable(player, entityTargetId, chunk);
            }
        }
    }

    public void HandleRequestPushMission(INetworkPlayer player, uint missionId)
    {
        ActivateMission(player, missionId);
    }

    public void HandleAbortCampaignMission(INetworkPlayer player, uint missionId)
    {
        AbortMission(player, missionId);
    }

    public void HandleDebugMission(INetworkPlayer player, uint missionId, string command)
    {
        if (string.Equals(command, "complete", StringComparison.OrdinalIgnoreCase))
        {
            CompleteMission(player, missionId);
        }
        else if (string.Equals(command, "abort", StringComparison.OrdinalIgnoreCase))
        {
            AbortMission(player, missionId);
        }
        else
        {
            ActivateMission(player, missionId);
        }
    }

    public IReadOnlyCollection<PlayerMissionState> GetPlayerMissions(ulong playerId)
    {
        return _playerMissions.TryGetValue(playerId, out var missions) ? missions.Values.ToList() : [];
    }

    public PlayerMissionState GetPlayerMission(ulong playerId, uint missionId)
    {
        return _playerMissions.TryGetValue(playerId, out var missions) && missions.TryGetValue(missionId, out var state) ? state : null;
    }

    private void OnCharacterDied(CharacterDiedEvent evt)
    {
        var victim = evt.Target;
        if (victim == null || victim.IsPlayerControlled)
        {
            return;
        }

        foreach (var player in _shard.Clients.Values)
        {
            if (!_playerMissions.TryGetValue(player.PlayerId, out var missions))
            {
                continue;
            }

            foreach (var mission in missions.Values)
            {
                if (mission.Status != 2)
                {
                    continue;
                }

                foreach (var obj in mission.Objectives.Values)
                {
                    if (obj.Status == 1)
                    {
                        AdvanceObjective(player, mission.MissionId, obj.ObjectiveIdx);
                        break;
                    }
                }
            }
        }
    }

    private void OnPlayerDisconnected(INetworkPlayer player)
    {
        if (player != null)
        {
            _playerMissions.TryRemove(player.PlayerId, out _);
        }
    }
}

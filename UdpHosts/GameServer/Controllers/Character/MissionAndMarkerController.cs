using System;
using System.Collections.Generic;
using System.Linq;
using Aero.Protocol;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.StaticDB;
using Serilog;

namespace GameServer.Controllers.Character;

[Typecode(GssCharacterView.MissionAndMarkerController)]
public class MissionAndMarkerController : Base
{
    private const int MaxBatchSize = 250;
    private ILogger _logger;

    public override void Init(INetworkClient client, IPlayer player, IShard shard, ILogger logger)
    {
        _logger = logger;
    }

    [MessageID(GssCharacterCommand.RequestAllAchievements)]
    public void RequestAllAchievements(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Information("Player 0x{PlayerId:X16} requested all achievements", player?.PlayerId ?? 0);

        var achievements = SDBInterface.GetAchievements()?.ToList() ?? [];
        var entityTargetId = player?.CharacterEntity?.EntityId ?? entityId;

        if (achievements.Count > 0)
        {
            var dataList = achievements.Select(a => new AchievementData
            {
                AchievementId = a.Id,
                Completed = 0
            }).ToList();

            foreach (var chunk in dataList.Chunk(MaxBatchSize))
            {
                var achievementsMsg = new Achievements
                {
                    Data = chunk
                };
                client.NetChannels[ChannelType.ReliableGss].SendMessage(achievementsMsg, entityTargetId);
            }
        }
        else
        {
            var emptyAchievements = new Achievements
            {
                Data = []
            };
            client.NetChannels[ChannelType.ReliableGss].SendMessage(emptyAchievements, entityTargetId);
        }

        var totalPoints = new TotalAchievementPoints
        {
            Points = 0
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(totalPoints, entityTargetId);
    }

    [MessageID(GssCharacterCommand.RequestAchievementStatus)]
    public void RequestAchievementStatus(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<RequestAchievementStatus>();
        _logger?.Information("Player 0x{PlayerId:X16} requested achievement status for {AchievementId}", player?.PlayerId ?? 0, request.AchievementId);

        var entityTargetId = player?.CharacterEntity?.EntityId ?? entityId;
        var statusMsg = new Achievements
        {
            Data =
            [
                new AchievementData
                {
                    AchievementId = request.AchievementId,
                    Completed = 0
                }
            ]
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(statusMsg, entityTargetId);
    }

    [MessageID(GssCharacterCommand.TryResumeTutorialChain)]
    public void TryResumeTutorialChain(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Information("Player 0x{PlayerId:X16} requested TryResumeTutorialChain", player?.PlayerId ?? 0);

        var entityTargetId = player?.CharacterEntity?.EntityId ?? entityId;
        var initEvt = new TutorialStateInitializeEvt
        {
            Data = []
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(initEvt, entityTargetId);
    }

    public void SendMissionsAvailable(INetworkClient client, ulong targetEntityId, uint missionId, byte availability = 1)
    {
        var msg = new MissionsAvailable
        {
            Missions =
            [
                new MissionsAvailableData
                {
                    MissionId = missionId,
                    MissionAvailability = availability,
                }
            ]
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(msg, targetEntityId);
    }

    public void SendMissionsAvailable(INetworkClient client, ulong targetEntityId, IEnumerable<MissionsAvailableData> missions)
    {
        var msg = new MissionsAvailable
        {
            Missions = missions.ToArray(),
            Unk2 = 0
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(msg, targetEntityId);
    }

    public void SendMissionActivationAck(INetworkClient client, ulong targetEntityId, uint missionId, byte success = 1, byte reason = 0)
    {
        var msg = new MissionActivationAck
        {
            MissionId = missionId,
            Success = success,
            Reason = reason,
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(msg, targetEntityId);
    }

    public void SendMissionObjectiveUpdated(INetworkClient client, ulong targetEntityId, ulong missionId, uint objectiveIdx, string title, string progress, byte status, float percentage)
    {
        var msg = new MissionObjectiveUpdated
        {
            MissionId = missionId,
            ObjectiveIdx = objectiveIdx,
            TextObjectiveTitle = title ?? string.Empty,
            TextObjectiveProgress = progress ?? string.Empty,
            Status = status,
            Unk3 = percentage,
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(msg, targetEntityId);
    }

    public void SendMissionStatusChanged(INetworkClient client, ulong targetEntityId, ulong missionId, byte status)
    {
        var msg = new MissionStatusChanged
        {
            MissionId = missionId,
            Status = status,
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(msg, targetEntityId);
    }
}
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
    private const int MaxBatchSize = 100;
    private ILogger _logger;

    public override void Init(INetworkClient client, IPlayer player, IShard shard, ILogger logger)
    {
        _logger = logger;
    }

    // prod-1962 Game.SendMissionUiMessage targets this controller (TC4/MID196).
    // Keep the BaseController route for compatibility, with identical receipt validation.
    [MessageID(GssCharacterCommand.ClientUIEvent)]
    public void ClientUIEvent(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        BaseController.HandleClientUIReceipt(client, player, packet);
    }

    [MessageID(GssCharacterCommand.RequestAllAchievements)]
    public void RequestAllAchievements(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        bool isLivePlayer = client is NetworkPlayer;
        RequestAllAchievements(client, player, entityId, packet, isLivePlayer);
    }

    public void RequestAllAchievements(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet, bool isLivePlayer)
    {
        _logger?.Information("Player 0x{PlayerId:X16} requested all achievements (isLivePlayer={IsLivePlayer})", player?.PlayerId ?? 0, isLivePlayer);

        var entityTargetId = player?.CharacterEntity?.EntityId ?? entityId;
        var character = player?.CharacterEntity;

        if (isLivePlayer)
        {
            // For live game clients, static achievements already exist in clientdb.sd2.
            // Synchronize only achievements the player has completed.
            // Flooding all 285+ SDB achievements causes 32-bit client memory pool exhaustion (2057MB) and crash.
            var completed = character?.CompletedAchievements?.ToList() ?? [];
            if (completed.Count > 0)
            {
                var dataList = completed.Select(id => new AchievementData
                {
                    AchievementId = id,
                    Completed = 1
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
            return;
        }

        // Unit test path: iterates mock SDBInterface missions
        var achievements = SDBInterface.GetAchievements()?.ToList() ?? [];

        if (achievements.Count > 0)
        {
            var dataList = achievements.Select(a => new AchievementData
            {
                AchievementId = a.Id,
                Completed = (byte)(character != null && character.CompletedAchievements.Contains(a.Id) ? 1 : 0)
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
        // NOTE: TotalAchievementPoints must NOT be sent to client!
        // In client build v1.5.1962, tfGameProtocolHandler::OnTotalAchievementPoints (0xecb130) asserts
        // and dereferences local player sub-object [LocalPlayer + 0x43c4] which is NULL in production,
        // triggering a fatal 0xC0000005 access violation crash. The client Lua UI computes total points
        // directly in UpdateTotalAchievementPoints() by querying Player.GetAchievementInfo().
    }

    [MessageID(GssCharacterCommand.RequestAchievementStatus)]
    public void RequestAchievementStatus(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<RequestAchievementStatus>();
        _logger?.Information("Player 0x{PlayerId:X16} requested achievement status for {AchievementId}", player?.PlayerId ?? 0, request.AchievementId);

        var entityTargetId = player?.CharacterEntity?.EntityId ?? entityId;
        var character = player?.CharacterEntity;
        var statusMsg = new Achievements
        {
            Data =
            [
                new AchievementData
                {
                    AchievementId = request.AchievementId,
                    Completed = (byte)(character != null && character.CompletedAchievements.Contains(request.AchievementId) ? 1 : 0)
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

        if (client.AssignedShard?.Missions != null && player is INetworkPlayer netPlayer)
        {
            client.AssignedShard.Missions.InitializePlayerMissions(netPlayer);
        }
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
        if (IsClientOnlyDaily(missionId)) return;
        var msg = new MissionActivationAck
        {
            MissionId = missionId,
            Success = success,
            Reason = reason,
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(msg, targetEntityId);
    }

    // Client RE (0xced755): the wire ObjectiveIdx must be the 0-based objective position (, < objective count; 0xced79a refuses idx >= count with "Could not find objectives for Mission N"); callers pass MissionService.WireObjectiveIdx(obj).
    public void SendMissionObjectiveUpdated(INetworkClient client, ulong targetEntityId, ulong missionId, uint objectiveIdx, string title, string progress, byte status, float percentage)
    {
        if (IsClientOnlyDaily(missionId)) return;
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
        if (IsClientOnlyDaily(missionId)) return;
        var msg = new MissionStatusChanged
        {
            MissionId = missionId,
            Status = status,
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(msg, targetEntityId);
    }

    // Daily challenges (Frequency 3) have no SDB objectives client-side; they live in SetClientDailyInfo only.
    private static bool IsClientOnlyDaily(ulong missionId)
        => SDBInterface.GetMission((uint)missionId)?.Frequency == 3;
}

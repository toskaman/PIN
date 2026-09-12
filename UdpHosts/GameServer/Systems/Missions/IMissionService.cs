using System.Collections.Generic;

namespace GameServer.Systems.Missions;

public interface IMissionService
{
    bool ActivateMission(INetworkPlayer player, uint missionId);
    bool UpdateObjectiveProgress(INetworkPlayer player, uint missionId, uint objectiveIdx, uint currentCount, uint targetCount);
    bool AdvanceObjective(INetworkPlayer player, uint missionId, uint objectiveIdx, uint amount = 1);
    bool CompleteObjective(INetworkPlayer player, uint missionId, uint objectiveIdx);
    bool CompleteMission(INetworkPlayer player, uint missionId);
    bool AbortMission(INetworkPlayer player, uint missionId);
    void HandleRequestMissionAvailability(INetworkPlayer player, ulong unk1, uint unk2);
    void HandleRequestPushMission(INetworkPlayer player, uint missionId);
    void HandleAbortCampaignMission(INetworkPlayer player, uint missionId);
    void HandleDebugMission(INetworkPlayer player, uint missionId, string command);
    IReadOnlyCollection<PlayerMissionState> GetPlayerMissions(ulong playerId);
    PlayerMissionState GetPlayerMission(ulong playerId, uint missionId);
}

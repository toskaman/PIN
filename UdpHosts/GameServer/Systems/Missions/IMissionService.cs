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
    void InitializePlayerMissions(INetworkPlayer player);
    /// <summary>Actual zone loading boundary; prior-zone readiness cannot authorize return rewards.</summary>
    void OnPlayerEnteringZone(INetworkPlayer player, uint zoneId)
    {
    }

    /// <summary>Called only after native owned-character Elite initialization at Ready.</summary>
    void OnPlayerReady(INetworkPlayer player)
    {
    }

    void CheckWaypointProximity(INetworkPlayer player, System.Numerics.Vector3 playerPosition);
    void HandleClientUIEvent(INetworkPlayer player, string uiEvent);
    /// <summary>Untrusted receipt from the client UI, rather than a verified server action.</summary>
    void HandleClientUIReceipt(INetworkPlayer player, string uiEvent) => HandleClientUIEvent(player, uiEvent);
    /// <summary>Called only after an accepted inventory slot operation.</summary>
    void HandleGearEquipped(INetworkPlayer player, int loadoutId, global::GameServer.Data.LoadoutSlotType slot, ulong itemGuid)
    {
        HandleClientUIEvent(player, "equip_item");
        HandleClientUIEvent(player, "slot_gear");
    }

    /// <summary>Round 8: re-evaluates level-gated objectives after a level-up.</summary>
    void OnPlayerStat(INetworkPlayer player, MissionStat stat, uint amount = 1);

    void OnPlayerLevelChanged(INetworkPlayer player)
    {
    }

    /// <summary>Round 9: secondary activation (daily / bounty).</summary>
    bool ActivateSecondaryMission(INetworkPlayer player, uint missionId) => ActivateMission(player, missionId);

    /// <summary>Round 9: encounter completion feeding objectives that name it.</summary>
    void OnEncounterCompleted(INetworkPlayer player, params string[] keywords)
    {
    }
    /// <summary>Called when a player enters a zone. Advances pre-instance deployment or open-world return objectives.</summary>
    void OnPlayerEnteredZone(INetworkPlayer player, uint zoneId);

    /// <summary>Called when an instanced encounter (boss fight) in a zone is successfully completed.</summary>
    void OnInstanceEncounterWon(INetworkPlayer player, uint zoneId, string bossName);

    /// <summary>Authoritative victory from the active encounter, including boss and participant evidence.</summary>
    void OnInstanceEncounterWon(INetworkPlayer player, Encounters.Encounters.TitanBossEncounter encounter)
    {
    }

    /// <summary>Returns true if the zone is an instanced story mission, raid, or operation.</summary>
    bool IsInstanceZone(uint zoneId);

    /// <summary>Resolves the mission ID associated with a story-mission or instance zone, if any.</summary>
    uint? GetMissionForZone(uint zoneId);

    /// <summary>Resolves the instance zone ID associated with a story mission, if any.</summary>
    uint? GetZoneForMission(uint missionId);

    IReadOnlyCollection<PlayerMissionState> GetPlayerMissions(ulong playerId);
    PlayerMissionState GetPlayerMission(ulong playerId, uint missionId);
    uint? FindNextAvailableMission(INetworkPlayer player, uint? justCompletedMissionId = null);
    CanonicalMissionReward ResolveMissionReward(uint missionId);
    void Tick(double deltaTime, ulong currentTime, System.Threading.CancellationToken ct);

    /// <summary>Removes and returns a player's in-memory mission state (zone transfer, release gate 2026-09-28).</summary>
    object ExportPlayerState(ulong playerId) => null;

    /// <summary>Adopts mission state exported by another shard's mission service.</summary>
    void ImportPlayerState(ulong playerId, object state)
    {
    }
}

public sealed record CanonicalMissionReward(uint Experience, IReadOnlyList<(uint ItemId, uint Quantity)> Items);

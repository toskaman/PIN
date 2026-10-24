using System;
using System.Collections.Concurrent;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.Systems.Encounters.Encounters;

namespace GameServer.Systems.Missions;

public partial class MissionService
{
    public const int CurrentInstanceEncounterVictoryVersion = 1;

    private readonly ConcurrentDictionary<ulong, (INetworkPlayer Player, CharacterEntity Character, uint ZoneId)> _pendingReturnArrivals = new();
    private readonly ConcurrentDictionary<ulong, INetworkPlayer> _returnRewardReadinessRequired = new();
    private readonly ConcurrentDictionary<ulong, (INetworkPlayer Player, CharacterEntity Character, uint ZoneId)> _returnRewardReadyPlayers = new();

    public void OnPlayerEnteringZone(INetworkPlayer player, uint zoneId)
    {
        if (player == null || !OwnsInstanceArrival(player, zoneId))
        {
            return;
        }

        // A real EnterZone starts a new native owned-character loading lifecycle,
        // including same-zone reentry. Playing from the prior zone is not readiness.
        _returnRewardReadinessRequired[player.PlayerId] = player;
        _returnRewardReadyPlayers.TryRemove(player.PlayerId, out _);
        _pendingReturnArrivals.TryRemove(player.PlayerId, out _);
    }

    public void OnPlayerReady(INetworkPlayer player)
    {
        ArmSpawnSettle(player);
        if (player == null || player.Status != IPlayer.PlayerStatus.Playing || player.NetClientStatus != ClientStatus.Connected ||
            !OwnsCheckpointPlayer(player) || player.CurrentZone?.ID != _shard.ZoneId)
        {
            return;
        }

        // NetworkPlayer invokes this only after the unchanged Elite cache initialization sends.
        _returnRewardReadyPlayers[player.PlayerId] = (player, player.CharacterEntity, player.CurrentZone.ID);
        CompleteVerifiedReturnAfterRestore(player);
    }

    private bool IsReturnRewardDeferred(INetworkPlayer player) =>
        _returnRewardReadinessRequired.TryGetValue(player.PlayerId, out var required) &&
        (!OwnsCheckpointPlayer(player) || !ReferenceEquals(required, player) || !_returnRewardReadyPlayers.TryGetValue(player.PlayerId, out var ready) ||
         !ReferenceEquals(ready.Player, player) || !ReferenceEquals(ready.Character, player.CharacterEntity) ||
         ready.ZoneId != player.CurrentZone?.ID || ready.ZoneId != _shard.ZoneId ||
         player.Status != IPlayer.PlayerStatus.Playing || player.NetClientStatus != ClientStatus.Connected);

    private void ClearReturnRewardReadiness(ulong playerId)
    {
        _returnRewardReadinessRequired.TryRemove(playerId, out _);
        _returnRewardReadyPlayers.TryRemove(playerId, out _);
    }

    private void CompleteVerifiedReturnAfterRestore(INetworkPlayer player)
    {
        LogReturnGate(player);
        // Fresh login announces EnterZone before EnterZoneAck restores checkpoints.
        // Consume only that observed arrival, never replay general zone interactions.
        if (IsReturnRewardDeferred(player) || !_pendingReturnArrivals.TryGetValue(player.PlayerId, out var arrival) ||
            !ReferenceEquals(arrival.Player, player) || arrival.ZoneId is not (448 or 1030 or 162) ||
            !ReferenceEquals(arrival.Character, player.CharacterEntity) ||
            !ReferenceEquals(player.AssignedShard, _shard) || !ReferenceEquals(player.CharacterEntity?.Shard, _shard) ||
            !ReferenceEquals(_shard.Missions, this) || !_shard.Clients.Values.Any(current => ReferenceEquals(current, player)) ||
            player.CurrentZone?.ID != arrival.ZoneId || _shard.ZoneId != arrival.ZoneId ||
            !_playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            return;
        }

        var verifiedReturns = missions.Values.Where(m => m.Status == 2 && HasVerifiedReturnVictory(m) &&
            m.Objectives.Values.Count(row => row.Status == 1) == 1).ToList();
        if (verifiedReturns.Count == 0)
        {
            // A daily-only or not-yet-hydrated dictionary does not consume a real arrival.
            return;
        }

        _pendingReturnArrivals.TryRemove(player.PlayerId, out _);

        foreach (var mission in verifiedReturns)
        {
            var active = mission.Objectives.Values.Where(row => row.Status == 1).ToList();
            if (active.Count != 1 || active[0].Order != mission.CurrentStageOrder || !IsBoundDungeonReturn(mission.MissionId, active[0]))
            {
                continue;
            }

            mission.InstanceEncounterWon = false;
            mission.InstanceEncounterVictoryVersion = 0;
            CompleteObjective(player, mission.MissionId, active[0].ObjectiveIdx);
        }
    }

    /// <summary>Round 26 (BUG-0140): names the first return-credit condition that fails, for live diagnosis.</summary>
    private void LogReturnGate(INetworkPlayer player)
    {
        if (player == null || !_playerMissions.TryGetValue(player.PlayerId, out var all) ||
            !all.Values.Any(m => m.Status == 2 && m.Objectives.Values.Any(r => r.Status == 1 && r.Order == m.CurrentStageOrder && IsBoundDungeonReturn(m.MissionId, r))))
        {
            return;
        }

        _pendingReturnArrivals.TryGetValue(player.PlayerId, out var arrival);
        string reason =
            IsReturnRewardDeferred(player) ? $"deferred (required={_returnRewardReadinessRequired.ContainsKey(player.PlayerId)}, ready={_returnRewardReadyPlayers.ContainsKey(player.PlayerId)}, status={player.Status}, net={player.NetClientStatus})" :
            arrival.Player == null ? "no pending arrival" :
            !ReferenceEquals(arrival.Player, player) ? "arrival from another player object" :
            !ReferenceEquals(arrival.Character, player.CharacterEntity) ? "arrival from another character object" :
            !ReferenceEquals(player.AssignedShard, _shard) ? "player assigned to another shard" :
            !ReferenceEquals(player.CharacterEntity?.Shard, _shard) ? "character on another shard" :
            !_shard.Clients.Values.Any(c => ReferenceEquals(c, player)) ? "player not in this shard's clients" :
            player.CurrentZone?.ID != arrival.ZoneId || _shard.ZoneId != arrival.ZoneId ? $"zone mismatch (player {player.CurrentZone?.ID}, shard {_shard.ZoneId}, arrival {arrival.ZoneId})" :
            !all.Values.Any(m => m.Status == 2 && HasVerifiedReturnVictory(m)) ? "no verified victory" :
            "ok";
        Logger.Information("Return gate for player 0x{PlayerId:X16} in zone {Zone}: {Reason}", player.PlayerId, _shard.ZoneId, reason);
    }

    private static bool ExactDungeonRow(ObjectiveProgress row, uint order, string title, string description) =>
        row.Order == order && row.WaypointId == 0 &&
        string.Equals(row.Title.TrimEnd('\0'), title, StringComparison.Ordinal) &&
        string.Equals(row.Description.TrimEnd('\0'), description, StringComparison.Ordinal);

    private static bool IsBoundDungeonEntry(uint missionId, ObjectiveProgress row) => missionId switch
    {
        815 => ExactDungeonRow(row, 2, "Travel to WARCOM", "Travel to WARCOM"),
        817 => ExactDungeonRow(row, 1, "Enter Instance", "Head to the Provided Coordinates"),
        // M07 safehouse (zone 1113): arriving at Kara's safehouse is the instance entry (BUG-0113).
        837 => ExactDungeonRow(row, 1, "Safehouse", "Rendezvous with Kara at the Safehouse"),
        743 => ExactDungeonRow(row, 2, "Enter Instance", "Get To The Accord Rally Point"),
        751 => ExactDungeonRow(row, 1, "Enter Instance", "Get to the Rendezvous Location"),
        810 => ExactDungeonRow(row, 1, "Enter Instance", "Take the Transport to WARCOM"),
        836 => ExactDungeonRow(row, 1, "Enter Instance", "Get to Thump Dump"),
        742 => ExactDungeonRow(row, 1, "Enter Instance", "Head to Thump Dump"),
        838 => ExactDungeonRow(row, 2, "Catch a ride to the safe house", "Get a ride to Bathsheba's Safe House"),
        497 => ExactDungeonRow(row, 1, "Enter Instance", "Secure Hamerkop"),
        861 or 862 => ExactDungeonRow(row, 2, "Enter Instance", "Take the Transport to the Faulkner"),
        747 => ExactDungeonRow(row, 2, "Enter Black Hills Hideout", "Enter Black Hills Hideout") ||
               ExactDungeonRow(row, 3, "Entering Hideout...", "Entering Hideout..."),
        506 or 502 or 491 or 507 => ExactDungeonRow(row, 2, "Wait to Deploy for Mission", "Wait to Deploy for Mission"),
        863 => ExactDungeonRow(row, 2, "Load Into Instance", "Waiting for Mission Transport"),
        1010 => ExactDungeonRow(row, 2, "Take Dropship", "Board the Dropship") ||
                ExactDungeonRow(row, 3, "Wait to Deploy for Mission", "Wait to Deploy for Mission"),
        1045 => ExactDungeonRow(row, 2, "Wait to Deploy", "Wait to Deploy"),
        _ => false,
    };

    // Narrow project compatibility for the two coarse return-only quests. This is not
    // retail level/NPC validation, and must never expand to other authored mission rows.
    private static bool IsReturnOnlyEntryCompatibility(uint missionId, ObjectiveProgress row) => missionId switch
    {
        506 => ExactDungeonRow(row, 0, "Explore ARES Jobs and Response Requests to Reach Level 25", "Explore ARES Jobs and Response Requests to Reach Level 25") ||
               ExactDungeonRow(row, 1, "Check in with Sergeant Cortese", "Check in with Sergeant Cortese"),
        502 => ExactDungeonRow(row, 0, "Reach Level Req (35)", "Explore ARES Jobs and Response Requests to Reach Level 35") ||
               ExactDungeonRow(row, 1, "Meet Oilspill at Andreev", "Meet Oilspill at Andreev Station"),
        _ => false,
    };

    private static bool IsBoundDungeonReturn(uint missionId, ObjectiveProgress row) =>
        (missionId is 506 or 502 && ExactDungeonRow(row, 3, "Return to New Eden", "Return to New Eden")) ||
        (missionId == 815 && ExactDungeonRow(row, 4, "Return to New Eden", "Return to New Eden after WARCOM Core Mission 01")) ||
        (missionId == 495 && ExactDungeonRow(row, 2, "Return to New Eden", "Return to New Eden"));

    private static bool HasVerifiedReturnVictory(PlayerMissionState mission) =>
        mission.InstanceEncounterWon && mission.InstanceEncounterVictoryVersion == CurrentInstanceEncounterVictoryVersion &&
        mission.Objectives.Values.Any(row => row.Status == 1 && row.Order == mission.CurrentStageOrder && IsBoundDungeonReturn(mission.MissionId, row));

    private static bool IsBoundDungeonVictory(uint missionId, ObjectiveProgress row, TitanBossEncounter encounter)
    {
        var config = encounter.Config;
        bool Boss(TitanType type, uint primary, uint secondary = 0) =>
            config.Type == type && config.BossMonsterId == primary && config.SecondaryBossMonsterId == secondary &&
            encounter.BossEntity?.TypeId == primary &&
            (secondary == 0 || encounter.SecondaryBossEntity?.TypeId == secondary);
        return missionId switch
        {
            // Round 23 (approximation, BUG-0107): the M01 WARCOM walk-through with Fuller is not scripted;
            // its configured instance boss (Chosen Shadow Operative 1196) closes the "Follow Fuller" row.
            815 => ExactDungeonRow(row, 3, "Follow Fuller through WARCOM", "Follow Fuller's Command through WARCOM") && Boss(TitanType.ShadowOperative, 1196),
            // M03 Crash Down (APPROXIMATION, BUG-0109): the rescue run has no scripted steps; its instance boss closes it.
            // M08 Catch of the Day (APPROXIMATION, BUG-0116): Kara's instructions end with the zone's Thrasher Behemoth.
            747 => ExactDungeonRow(row, 4, "Follow Kara Instructions", "Follow Kara Instructions") && Boss(TitanType.ThrasherBehemoth, 2342),
            // M12 Prison Break (zone 1155, BUG-0118): the instance row is closed by the zone's Prison Warden.
            497 => ExactDungeonRow(row, 3, "PrisonBreak Instance", "") && Boss(TitanType.PrisonWarden, 543),
            // M16 Unearthed (zone 864, queue 2102, BUG-0121): the closing row is reached by beating the instance Colossus.
            491 => ExactDungeonRow(row, 3, "Go to the Bandit Cave", "Go to the Bandit Cave") && Boss(TitanType.Colossus, 22),
            495 => ExactDungeonRow(row, 1, "Travel to Harvester Island and Rescue Oilspill", "Travel to Harvester Island and Rescue Oilspill") && Boss(TitanType.AmbushCommander, 2104),
            862 => ExactDungeonRow(row, 19, "Mission Complete", "Defeat Agrievan") && Boss(TitanType.Agrievan, 2276),
            863 => ExactDungeonRow(row, 3, "Mission Final Victory Objective", "(fka Deliver the Recorder to the Devilhawks)") && Boss(TitanType.AliyanTarantus, 2286, 2287),
            1010 => ExactDungeonRow(row, 4, "Complete Mission", "Complete Mission Inside Instance") && Boss(TitanType.GateKeeper, 1658),
            507 => ExactDungeonRow(row, 3, "Complete Mission in Instance", "Complete Mission in Instance") && Boss(TitanType.BlackwaterCore, 22),
            1045 => ExactDungeonRow(row, 3, "Complete Mission", "Complete Mission") && Boss(TitanType.CoreTitan, 3133),
            // Round 22l (approximation): the M11 instance boss is Ogrix 2272, named by the objective row itself.
            836 => ExactDungeonRow(row, 11, "Kill Executioner", "Defeat The Executioner") && Boss(TitanType.ExtractionCarrier, 2332),
            838 => ExactDungeonRow(row, 20, "Kill Boss", "Defeat Ogrix") && Boss(TitanType.ChosenHarbinger, 2272),
            506 => IsBoundDungeonReturn(missionId, row) && Boss(TitanType.CryoMech, 2159),
            502 => IsBoundDungeonReturn(missionId, row) && Boss(TitanType.OphanimOverseer, 2159),
            // Ogrix/Executioner candidates exist in SDB, but configured encounters do not
            // match them. Unknown bindings are intentionally rejected.
            _ => false,
        };
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(ulong PlayerId, uint MissionId), TitanBossEncounter> _earlyInstanceVictories = new();

    /// <summary>Round 24b (BUG-0131): credits an instance boss beaten before its bound row became current.</summary>
    internal void TryCreditEarlyInstanceVictory(INetworkPlayer player, PlayerMissionState mission)
    {
        if (player == null || mission == null || mission.Status != 2 ||
            !_earlyInstanceVictories.TryGetValue((player.PlayerId, mission.MissionId), out var encounter))
        {
            return;
        }

        var authorized = mission.Objectives.Values
            .Where(row => row.Status == 1 && row.Order == mission.CurrentStageOrder && IsBoundDungeonVictory(mission.MissionId, row, encounter))
            .ToList();
        if (authorized.Count == 0 || !_earlyInstanceVictories.TryRemove((player.PlayerId, mission.MissionId), out _))
        {
            return;
        }

        mission.InstanceEncounterWon = true;
        mission.InstanceEncounterVictoryVersion = CurrentInstanceEncounterVictoryVersion;
        foreach (var row in authorized)
        {
            if (!IsBoundDungeonReturn(mission.MissionId, row))
            {
                CompleteObjective(player, mission.MissionId, row.ObjectiveIdx);
            }
        }

        PersistMissionCheckpoints(player);
    }

    public void OnInstanceEncounterWon(INetworkPlayer player, TitanBossEncounter encounter)
    {
        if (player == null || encounter == null || !ReferenceEquals(encounter.Shard, _shard) ||
            !encounter.HasVerifiedVictory || !encounter.IsEligibleParticipant(player) ||
            !_shard.Encounters.TryGetValue(encounter.EntityId, out var active) || !ReferenceEquals(active, encounter) ||
            !ZoneToMissionMap.TryGetValue(_shard.ZoneId, out var missionId) ||
            !_playerMissions.TryGetValue(player.PlayerId, out var missions) ||
            !missions.TryGetValue(missionId, out var mission) || mission.Status != 2)
        {
            return;
        }

        var snapshot = mission.Objectives.Values.Where(row => row.Status == 1 && row.Order == mission.CurrentStageOrder).ToList();
        var authorized = snapshot.Where(row => IsBoundDungeonVictory(missionId, row, encounter)).ToList();
        if (authorized.Count == 0)
        {
            // Round 24b (BUG-0131): the instance boss is alive from the moment the instance loads, so a
            // player can beat it before the story reaches its bound row (836 stage 10 vs "Kill Executioner"
            // at 11). Remember the verified victory and credit it when that row becomes current, instead of
            // leaving the mission soft-locked behind a boss that no longer exists.
            if (mission.Objectives.Values.Any(row => row.Order > mission.CurrentStageOrder && IsBoundDungeonVictory(missionId, row, encounter)))
            {
                _earlyInstanceVictories[(player.PlayerId, missionId)] = encounter;
                Logger.Information("Encounter {EncounterId} beaten early for mission {MissionId} stage {Stage}; credit deferred to its bound row", encounter.EntityId, missionId, mission.CurrentStageOrder);
                return;
            }

            Logger.Warning("Encounter {EncounterId} victory has no bound objective for mission {MissionId} stage {Stage}; no progression credited", encounter.EntityId, missionId, mission.CurrentStageOrder);
            return;
        }

        mission.InstanceEncounterWon = true;
        mission.InstanceEncounterVictoryVersion = CurrentInstanceEncounterVictoryVersion;
        foreach (var row in authorized)
        {
            if (!IsBoundDungeonReturn(missionId, row))
            {
                CompleteObjective(player, missionId, row.ObjectiveIdx);
            }
        }

        PersistMissionCheckpoints(player);
    }
}

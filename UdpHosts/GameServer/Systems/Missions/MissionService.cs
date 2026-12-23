using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Enums;
using PersonalMapMarkerData = AeroMessages.GSS.Character.Controller.PersonalMapMarkerData;
using GameServer.StaticDB;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.SystemEvents;
using System.Text.RegularExpressions;
using Serilog;

namespace GameServer.Systems.Missions;

public partial class MissionService : IMissionService
{
    private const int MaxBatchSize = 250;
    private static readonly ILogger Logger = Log.ForContext<MissionService>();

    public static readonly uint[] CopacabanaTutorialMissionChain =
    [
        469, // SIN Uplink: Copacabana
        425, // Introduction to the Battleframe Garage
        636, // SIN Uplink Repaired: Copacabana
        475, // Travel to the Cliff-side Cave North of Copacabana
        470, // Investigate Verides SIN Relay Station
        471, // Use a Glider to reach the Mountain Base
        472, // Retake the SIN Server Core
        473, // Assist the Accord Thumper North of Copacabana
        474  // Investigate the Melding Signature
    ];

    public static readonly Dictionary<uint, CanonicalMissionReward> KnownCanonicalMissionRewards = new()
    {
        // Copacabana Starter / NPE Tutorial Mission Chain
        [469] = new(250, [(10, 10)]), // SIN Uplink: Copacabana
        [425] = new(500, [(10, 50)]), // Introduction to the Battleframe Garage
        [636] = new(500, [(10, 50)]), // SIN Uplink Repaired: Copacabana
        [475] = new(750, [(10, 75)]), // Travel to the Cliff-side Cave North of Copacabana
        [470] = new(1000, [(10, 100)]), // Investigate Verides SIN Relay Station
        [471] = new(1250, [(10, 125)]), // Use a Glider to reach the Mountain Base
        [472] = new(1500, [(10, 150)]), // Retake the SIN Server Core
        [473] = new(2000, [(10, 200), (75117, 1)]), // Assist the Accord Thumper North of Copacabana (Stock Personal Thumper)
        [474] = new(2500, [(10, 250)]), // Investigate the Melding Signature
        [448] = new(500, [(10, 50), (75117, 1)]), // Receive a Scan Hammer and Thumper
        [479] = new(5000, [(10, 500), (78038, 1)]), // ARES Graduation (Pilot Token)
        [505] = new(1000, [(10, 100)]), // ARES Job Board Introduction
        [495] = new(5000, [(10, 500), (142183, 1)]), // Accord Mission: Crash Down (Secure Locker)
        [497] = new(12000, [(10, 1200), (142183, 1)]), // Accord Mission: Prison Break (Secure Locker)
        [491] = new(20000, [(10, 2000), (142183, 1)]), // Accord Mission: Unearthed (Secure Locker)
        [502] = new(22000, [(10, 2200), (142183, 1)]), // Accord Mission: Vagrant Dawn (Secure Locker)
        [536] = new(5000, [(10, 500), (117583, 1)]), // Saddle Up (Blueprint: Cobra XLR)
        [633] = new(500, [(10, 50)]), // Accord Motor Pool
        [635] = new(500, [(10, 50)]), // Battleframe Loadout
        [639] = new(500, [(10, 50)]), // Resupply Ammo
        [671] = new(500, [(10, 50)]), // Calldown Training
        [849] = new(2500, [(10, 250), (117583, 1)]), // Reputation Reward: Your First Vehicle! (Blueprint: Cobra XLR)
        [866] = new(1000, [(10, 100)]), // Gearing Up: Equipping Perks
        [867] = new(1000, [(10, 100)]), // Gearing Up: Repairing Gear
        [868] = new(3000, [(10, 300)]), // ARES Response Requested
        [869] = new(1000, [(10, 100)]), // Gearing Up: Salvaging and Tinkering
        [1025] = new(500, [(10, 50)]), // The Red Bean Store
        [1045] = new(15000, [(10, 1500), (142183, 1)]), // Accord Mission: Homecoming (Secure Locker)
        [489] = new(30000, [(10, 3000), (96581, 1)]), // Blackwater Anomaly (Warpaint: Blackwater)
        [506] = new(20000, [(10, 2000), (142183, 1)]), // Accord Mission: Icebreaker (Secure Locker)
        [507] = new(25000, [(10, 2500), (142183, 1)]), // Accord Mission: Razor's Edge (Secure Locker)
        [709] = new(45000, [(10, 4500), (142183, 1), (142230, 1)]), // Operation Miru (Secure Locker, Key Fragment)
        [850] = new(45000, [(10, 4500), (142183, 1), (142230, 1)]), // Operation Hightide (Secure Locker, Key Fragment)
        [815] = new(9000, [(10, 900), (142183, 1), (142230, 1)]), // Accord Mission: Everything is Shadow
        [817] = new(9000, [(10, 900), (142183, 1), (142230, 1)]), // Accord Mission: Bathsheba
        [743] = new(11000, [(10, 1100), (142183, 1), (142230, 1)]), // Accord Mission: Razorwind
        [751] = new(12000, [(10, 1200), (142183, 1), (142230, 1)]), // Accord Mission: No Exit
        [837] = new(15000, [(10, 1500), (142183, 1), (142230, 1)]), // Accord Mission: Safe House
        [747] = new(16000, [(10, 1600), (142183, 1), (142230, 1)]), // Accord Mission: Trespass
        [836] = new(17000, [(10, 1700), (142183, 1), (142230, 1)]), // Accord Mission: Catch of the Day
        [742] = new(18000, [(10, 1800), (142183, 1), (142230, 1)]), // Accord Mission: Taken
        [810] = new(16000, [(10, 1600), (142183, 1), (142230, 1)]), // Accord Mission: Off the Grid
        [838] = new(18000, [(10, 1800), (142183, 1), (142230, 1)]), // Accord Mission: Consequence
        [861] = new(23000, [(10, 2300), (142183, 1), (142230, 1)]), // Accord Mission: Accelerate
        [862] = new(28000, [(10, 2800), (142183, 1), (142230, 1)]), // Accord Mission: Agrievan
        [863] = new(33000, [(10, 3300), (142183, 1), (142230, 1)]), // Accord Mission: S.O.S.
        [1010] = new(38000, [(10, 3800), (142183, 1), (142230, 1)]), // Accord Mission: Gatecrasher
        [1163] = new(45000, [(10, 4500), (142183, 1), (142230, 1)]), // Defense of Dredge Raid
        [1089] = new(35000, [(10, 3500), (142183, 1), (142230, 1)]), // Operation: The ARES Team
    };

    public static readonly Dictionary<uint, uint> ZoneToMissionMap = new()
    {
        [1100] = 815,   // M01: Everything Is Shadow
        [1104] = 817,   // M02: Bathsheba
        [1003] = 495,   // M03: Crash Down
        [1102] = 743,   // M04: Razorwind
        [1117] = 751,   // M05: No Exit
        [1113] = 837,   // M06: Safe House
        [1101] = 810,   // M07: Trespass (ZoneRecord 1101 = mission 810)
        [1134] = 747,   // M08: Catch Of The Day
        [1099] = 836,   // M09: Taken
        [1106] = 742,   // M10: Off The Grid
        [1114] = 838,   // M11: Consequence
        [1155] = 497,   // M12: Prison Break
        [1154] = 861,   // M13: Accelerate
        [1008] = 506,   // M14: Icebreaker
        [803]  = 862,   // M15: Agrievan
        [864]  = 491,   // M16: Unearthed
        [1151] = 863,   // M17: SOS
        [1007] = 502,   // M18: Vagrant Dawn
        [1171] = 1010,  // M19: Gatecrasher
        [833]  = 507,   // M20: Razor's Edge / BWA
        [1181] = 1045,  // M22: Homecoming
        [1069] = 709,   // Operation Miru
        [1093] = 850,   // Operation High Tide
    };

    public static readonly Dictionary<uint, uint> MissionToZoneMap = new()
    {
        [815]  = 1100,  // M01
        [817]  = 1104,  // M02
        [495]  = 1003,  // M03
        [743]  = 1102,  // M04
        [751]  = 1117,  // M05
        [837]  = 1113,  // M06
        [810]  = 1101,  // M07
        [747]  = 1134,  // M08
        [836]  = 1099,  // M09
        [742]  = 1106,  // M10
        [838]  = 1114,  // M11
        [497]  = 1155,  // M12
        [861]  = 1154,  // M13
        [506]  = 1008,  // M14
        [862]  = 803,   // M15
        [491]  = 864,   // M16
        [863]  = 1151,  // M17
        [502]  = 1007,  // M18
        [1010] = 1171,  // M19
        [507]  = 833,   // M20
        [1045] = 1181,  // M22
        [709]  = 1069,  // Operation Miru
        [850]  = 1093,  // Operation High Tide
    };

    private readonly IShard _shard;
    private readonly ConcurrentDictionary<ulong, ConcurrentDictionary<uint, PlayerMissionState>> _playerMissions = new();

    public MissionService(IShard shard, IEventBus eventBus)
    {
        _shard = shard;
        eventBus.Subscribe<CharacterDiedEvent>(OnCharacterDied);
        eventBus.Subscribe<CharacterRevivedEvent>(OnCharacterRevived);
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
            var ordered = objectives.OrderBy(o => o.Order).ThenBy(o => o.WaypointId).ToList();
            var minOrder = ordered.Min(o => o.Order);
            var maxOrder = ordered.Max(o => o.Order);

            state.CurrentStageOrder = minOrder;
            state.MaxStageOrder = maxOrder;

            uint idx = 1;
            foreach (var obj in ordered)
            {
                uint detectedTarget = 1;
                var targetMatch = Regex.Match(obj.Name ?? string.Empty, @"\{(\d+)\}\s*/\s*\{(\d+)\}");
                if (targetMatch.Success && uint.TryParse(targetMatch.Groups[2].Value, out var targetVarId))
                {
                    detectedTarget = targetVarId == 37527 ? 3u : 1u;
                }

                // Round 8: "Kill 5 Chosen Grunts", "Defeat 15 Chosen" - the count is written in the objective text
                // (the {a}/{b} variables are encounter-script slots the client cannot resolve).
                if (detectedTarget == 1 && (IsKillObjective(obj.Name) || IsKillObjective(obj.Description)))
                {
                    detectedTarget = ParseObjectiveCount(obj.Name) ?? ParseObjectiveCount(obj.Description) ?? 1u;
                }

                var initialTitle = FormatObjectiveString(obj.Name ?? string.Empty, 0, detectedTarget);
                var initialDesc = FormatObjectiveString(obj.Description ?? string.Empty, 0, detectedTarget);
                var initialText = !string.IsNullOrWhiteSpace(initialDesc) ? initialDesc : (!string.IsNullOrWhiteSpace(initialTitle) ? initialTitle : "Objective");
                var progress = new ObjectiveProgress
                {
                    ObjectiveIdx = idx,
                    WaypointId = obj.WaypointId,
                    Title = initialTitle,
                    Description = initialDesc,
                    ProgressText = initialText,
                    Order = obj.Order,
                    HasUiPopup = obj.HasUiPopup,
                    ShowSINTrail = (byte)(obj.WaypointId > 0 ? 1 : obj.ShowSINTrail),
                    Status = (byte)(obj.Order == minOrder ? 1 : 0),
                    Percentage = 0.0f,
                    CurrentCount = 0,
                    TargetCount = detectedTarget
                };
                state.Objectives[idx] = progress;
                idx++;
            }
        }
        else
        {
            state.CurrentStageOrder = 0;
            state.MaxStageOrder = 0;
            var progress = new ObjectiveProgress
            {
                ObjectiveIdx = 1,
                Title = "Complete Objective",
                Description = string.Empty,
                ProgressText = "Complete Objective",
                Order = 0,
                HasUiPopup = 0,
                ShowSINTrail = 0,
                Status = 1,
                Percentage = 0.0f,
                CurrentCount = 0,
                TargetCount = 1
            };
            state.Objectives[1] = progress;
        }

        var checkpointRestored = ApplyPendingCheckpoint(player, state);
        missions[missionId] = state;
        if (player.CharacterEntity != null && !_secondaryActivation)
        {
            player.CharacterEntity.ActiveMissionId = missionId;

            // PIN RECONSTRUCTION FIX (2026-09-19): keep synchronous file-backed persistence off the game tick thread (see AddExperience in CharacterEntity.cs for full rationale).
        }

        if (_inUiEvent)
        {
            state.ActivatedAtMs = Environment.TickCount64; // chained from a UI event (see HandleClientUIEvent)
        }

        Logger.Information("Player 0x{PlayerId:X16} activated mission {MissionId} ({ObjectiveCount} objectives, Stage {Stage}/{MaxStage})", player.PlayerId, missionId, state.Objectives.Count, state.CurrentStageOrder, state.MaxStageOrder);

        controller.SendMissionActivationAck(player, entityTargetId, missionId, success: 1, reason: 0);
        controller.SendMissionStatusChanged(player, entityTargetId, missionId, status: 2);

        foreach (var obj in state.Objectives.Values.OrderBy(o => o.ObjectiveIdx))
        {
            controller.SendMissionObjectiveUpdated(player, entityTargetId, missionId, WireObjectiveIdx(obj), obj.Title, obj.ProgressText, obj.Status, obj.Percentage);
        }

        // PIN RECONSTRUCTION FIX (BUG-0080, 2026-09-22): every A.E.R.O./SIN directive
        // notification in this file used to be sent twice - once on ChatChannel.SinMessenger
        // (the correct channel for AI/quest-giver messages, confirmed by the equivalent single
        // send in EndInteractionCommand.cs's door-access message) and again, verbatim, on
        // ChatChannel.Say (local player speech - also relayed to /emote). Since both channels
        // render in the client's default chat log, every mission event (assign, checkpoint,
        // next objective, completion, waypoint) showed as a duplicated line. Removed the
        // redundant ChatChannel.Say sends throughout this file; ChatChannel.SinMessenger alone
        // matches original game behavior.
        var firstActiveObj = state.Objectives.Values.FirstOrDefault(o => o.Status == 1);
        var missionName = firstActiveObj != null && !string.IsNullOrWhiteSpace(firstActiveObj.Title) ? firstActiveObj.Title : $"Mission {missionId}";
        player.SendChat($"[A.E.R.O.] Directive Assigned: {missionName}", ChatChannel.SinMessenger);

        if (firstActiveObj != null)
        {
            var desc = !string.IsNullOrWhiteSpace(firstActiveObj.Description) ? firstActiveObj.Description : firstActiveObj.Title;
            player.SendChat($"[A.E.R.O.] Current Objective: {firstActiveObj.Title} - {desc}", ChatChannel.SinMessenger);
        }

        UpdateMissionMapMarker(player, state);

        // Only a successfully restored checkpoint suppresses activation side effects.
        // Rejected checkpoints must follow ordinary activation, including script delays.
        if (!checkpointRestored && firstActiveObj != null && IsInternalScriptObjective(firstActiveObj, player) && !HasSequence(missionId, firstActiveObj.Order))
        {
            Logger.Information("Auto-advancing initial internal script objective {ObjIdx} ('{Title}', '{Desc}') for Mission {MissionId}",
                firstActiveObj.ObjectiveIdx, firstActiveObj.Title, firstActiveObj.Description, missionId);
            AdvanceObjective(player, missionId, firstActiveObj.ObjectiveIdx);
        }
        else if (checkpointRestored && firstActiveObj != null && firstActiveObj.WaypointId == 0 &&
                 IsInternalScriptObjective(firstActiveObj, player) && state.Status == 2 && state.CurrentStageOrder > 0 && !HasSequence(missionId, firstActiveObj.Order))
        {
            // A checkpoint saved on a target-less closing row (849 "Enjoy Your New Ride!") would otherwise leave
            // the mission stuck after reconnect: nothing else ever completes such a row.
            AdvanceObjective(player, missionId, firstActiveObj.ObjectiveIdx);
        }

        if (state.Status == 2)
        {
            PlayStageDialogs(player, missionId, state.CurrentStageOrder);
        }

        // A checkpoint restored on an instance-entry row (815 "Travel to WARCOM") must still get its transport.
        if (checkpointRestored && state.Status == 2 && MissionToZoneMap.TryGetValue(missionId, out var entryZone) && _shard.ZoneId != entryZone)
        {
            ScheduleInstanceTransport(player, state, entryZone);
        }
        else if (checkpointRestored && state.Status == 2 && !MissionToZoneMap.ContainsKey(missionId))
        {
            // Open-world directed steps (868 timers/waves) must be re-armed after a reconnect.
            OnDirectedStageActivated(player, state);
        }

        PersistMissionCheckpoints(player);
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

        // Any real progress ends the UI-event grace of a mission chained from a UI event.
        state.ActivatedAtMs = 0;

        if (!state.Objectives.TryGetValue(objectiveIdx, out var obj))
        {
            return false;
        }

        obj.CurrentCount = currentCount;
        obj.TargetCount = targetCount > 0 ? targetCount : (obj.TargetCount > 0 ? obj.TargetCount : 1);
        obj.Percentage = Math.Clamp((float)obj.CurrentCount / obj.TargetCount, 0.0f, 1.0f);
        obj.Title = FormatObjectiveString(obj.Title, obj.CurrentCount, obj.TargetCount);
        obj.Description = FormatObjectiveString(obj.Description, obj.CurrentCount, obj.TargetCount);
        var baseDesc = !string.IsNullOrWhiteSpace(obj.Description) ? obj.Description : (!string.IsNullOrWhiteSpace(obj.Title) ? obj.Title : "Objective");
        obj.ProgressText = obj.TargetCount > 1 ? $"{obj.CurrentCount}/{obj.TargetCount}" : baseDesc;
        obj.Status = obj.CurrentCount >= obj.TargetCount ? (byte)2 : (byte)1;

        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();
        controller.SendMissionObjectiveUpdated(player, entityTargetId, missionId, WireObjectiveIdx(obj), obj.Title, obj.ProgressText, obj.Status, obj.Percentage);

        if (obj.Status == 2)
        {
            player.SendChat($"[A.E.R.O.] Checkpoint completed: {obj.Title}", ChatChannel.SinMessenger);
        }

        // Check if current stage completed
        if (state.IsCurrentStageComplete())
        {
            // Find next stage in DAG
            var nextStages = state.Objectives.Values
                .Where(o => o.Order > state.CurrentStageOrder)
                .OrderBy(o => o.Order)
                .ToList();

            if (nextStages.Count > 0)
            {
                var nextOrder = nextStages.First().Order;
                state.CurrentStageOrder = nextOrder;

                var newObjectives = state.Objectives.Values
                    .Where(o => o.Order == nextOrder)
                    .OrderBy(o => o.ObjectiveIdx)
                    .ToList();

                foreach (var nextObj in newObjectives)
                {
                    nextObj.Status = 1; // Activate newly unlocked stage objective
                    var nextDesc = !string.IsNullOrWhiteSpace(nextObj.Description) ? nextObj.Description : (!string.IsNullOrWhiteSpace(nextObj.Title) ? nextObj.Title : "Objective");
                    nextObj.ProgressText = nextObj.TargetCount > 1 ? $"{nextObj.CurrentCount}/{nextObj.TargetCount}" : nextDesc;
                    controller.SendMissionObjectiveUpdated(player, entityTargetId, missionId, WireObjectiveIdx(nextObj), nextObj.Title, nextObj.ProgressText, nextObj.Status, nextObj.Percentage);

                    player.SendChat($"[A.E.R.O.] Next Objective: {nextObj.Title} - {nextDesc}", ChatChannel.SinMessenger);

                    if (nextObj.Title.Contains("equip", StringComparison.OrdinalIgnoreCase) || nextObj.Description.Contains("equip", StringComparison.OrdinalIgnoreCase))
                    {
                        player.SendChat("[A.E.R.O.] Tip: Open your Battleframe Garage ('P') or Inventory ('I') to equip items.", ChatChannel.SinMessenger);
                    }

                    if (nextObj.HasUiPopup == 1)
                    {
                        player.SendDebugChat($"[MISSION] New Objective: {nextObj.Title}");
                    }

                    // Round 26: 497 "Complete Advanced Battlelab / Upgrade to an Advanced Battleframe" is met at once by a
                    // player who already owns an advanced frame (the store refuses to sell an owned frame, so the
                    // purchase event that normally closes it could never come).
                    if (IsAdvancedFrameRow(nextObj) && OwnsAdvancedFrame(player))
                    {
                        AdvanceObjective(player, missionId, nextObj.ObjectiveIdx);
                        continue;
                    }

                    // Auto-advance internal script / checkpoint objectives with no interaction target
                    if (IsInternalScriptObjective(nextObj, player) && !HasSequence(missionId, nextObj.Order))
                    {
                        Logger.Information("Auto-advancing internal script checkpoint objective {ObjIdx} ('{Title}', '{Desc}') for Mission {MissionId}",
                            nextObj.ObjectiveIdx, nextObj.Title, nextObj.Description, missionId);
                        AdvanceObjective(player, missionId, nextObj.ObjectiveIdx);
                    }
                }


                UpdateMissionMapMarker(player, state);
                OnDirectedStageActivated(player, state);
            }
            else
            {
                // All stages complete!
                CompleteMission(player, missionId);
            }
        }

        PersistMissionCheckpoints(player);
        return true;
    }

    internal static bool IsAdvancedFrameRow(ObjectiveProgress row)
    {
        var title = (row.Title ?? string.Empty).ToLowerInvariant();
        var desc = (row.Description ?? string.Empty).ToLowerInvariant();
        return title.Contains("advanced battlelab") || desc.Contains("advanced battleframe");
    }

    private static bool OwnsAdvancedFrame(INetworkPlayer player) =>
        player?.Inventory?.GetLoadoutChassisIds().Any(Shared.Common.Economy.StoreCatalog.IsFrameForSale) == true;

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

        PlayCompletionDialogs(player, missionId);

        state.Status = 3;
        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();
        controller.SendMissionStatusChanged(player, entityTargetId, missionId, status: 3);

        var mission = SDBInterface.GetMission(missionId);
        var resolvedReward = ResolveMissionReward(missionId);
        uint missionXp = resolvedReward.Experience;
        if (missionXp > 0)
        {
            player.CharacterEntity?.AddExperience(missionXp, rewardType: (byte)XpRewardType.FromMission);
        }

        ClearMissionMapMarker(player, state);

        var rewardsList = new List<RewardInfoData>();
        if (resolvedReward.Items != null && resolvedReward.Items.Count > 0)
        {
            foreach (var (itemId, quantity) in resolvedReward.Items)
            {
                player.Inventory?.AddItemOrResource(itemId, quantity);

                rewardsList.Add(new RewardInfoData
                {
                    SdbId = itemId,
                    Quantity = (ushort)quantity,
                    Quality = 0,
                    Boosted = 0,
                    Module1 = 0,
                    Module2 = 0,
                    Unk = 0
                });

                Logger.Information("Player 0x{PlayerId:X16} rewarded {Quantity}x Item {ItemId} for Mission {MissionId}", player.PlayerId, quantity, itemId, missionId);
            }
        }

        if (player.NetChannels != null && player.CharacterEntity != null && player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var reliableChannel))
        {
            var displayRewards = new DisplayRewards
            {
                ResourceTargetId = new EntityId { Backing = 0 },
                Experience = missionXp,
                Reputations = [],
                Rewards1 = [.. rewardsList],
                Rewards2 = [],
                Stats = [],
                Unk1 = 0,
                IndexId = 1,
                DisplayQuality = 2,
                ScreenType = 0,
                ResourceTargetType = 0,
                TitleTextId = mission?.LocalizedNameId > 0 ? mission.LocalizedNameId : 11861,
            };

            reliableChannel.SendMessage(displayRewards, player.CharacterEntity.EntityId);
        }

        Logger.Information("Player 0x{PlayerId:X16} completed Mission {MissionId} (+{Xp} XP)", player.PlayerId, missionId, missionXp);

        // NPE 851 "Take the Dropship to Copacabana": the row's waypoint (805) is the dropship on top of Mushroom Rock;
        // taking it flies the player to Copacabana. The flight cinematic is not reconstructed: the player is
        // moved to the Copacabana landing (default spawn) when the row completes.
        if (missionId == 851 && player.CharacterEntity != null && _shard?.Movement != null && _shard.ZoneId == 448)
        {
            _shard.Movement.TeleportCharacter(player, player.CharacterEntity, new Vector3(-380.0f, -428.0f, 428.5f));
        }

        // Special handling for Mission 636 & 469: Copacabana SIN Uplink Repaired / Fog of War
        if (missionId == 636 || missionId == 469)
        {
            // PIN RECONSTRUCTION FIX (BUG-0076): centralised in MapUnlocks, and applied for the
            // zone the player is actually in rather than always New Eden's.
            World.MapUnlocks.Grant(_shard, player.CharacterEntity, _shard?.ZoneId ?? 448);

            player.SendChat("[A.E.R.O.] \"And we're in! Copacabana SIN Uplink connection re-established. Great work, 35!\"", ChatChannel.SinMessenger);

            if (player.NetChannels != null && player.CharacterEntity != null && player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var reliableChannelRadio))
            {
                var radioMsg = new AeroMessages.GSS.Generic.SendRadioMessage
                {
                    Unk1 = 356, // Aero characterTypeId
                    Unk2 = 0
                };
                reliableChannelRadio.SendMessage(radioMsg, player.CharacterEntity.EntityId);
            }
        }

        if (player.CharacterEntity != null)
        {
            player.CharacterEntity.CompletedMissions.Add(missionId);
            if (player.CharacterEntity.ActiveMissionId == missionId)
            {
                player.CharacterEntity.ActiveMissionId = 0;
            }
        }

        PersistMissionCheckpoints(player);
        if (BountyBoard.IsBountyMission(missionId))
        {
            // Round 9: bounty completed - card turns complete (BountyStatusChanged), +1 bounty point.
            if (player.NetChannels != null && player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var bountyChannel) && player.CharacterEntity != null)
            {
                bountyChannel.SendMessage(new BountyStatusChanged { BountyDefId = missionId, Status = 3 }, player.CharacterEntity.EntityId);
            }

            Shared.Common.Economy.EconomyLedger.Update(player.CharacterId, e => e.AchievementCounters["BountyPoints"] = e.AchievementCounters.GetValueOrDefault("BountyPoints") + 1);
        }
        else if (SDBInterface.GetMission(missionId)?.Frequency != 3)
        {
            AdvanceMissionProgression(player, missionId); // Round 9: a daily never replaces the campaign mission
        }

        return true;
    }

    public CanonicalMissionReward ResolveMissionReward(uint missionId)
    {
        if (KnownCanonicalMissionRewards.TryGetValue(missionId, out var canonical))
        {
            return canonical;
        }

        var mission = SDBInterface.GetMission(missionId);
        uint xp = mission?.Points ?? 0;

        // If SDB Points == 0, check GoldenPath display level for scaled quest XP
        if (xp == 0)
        {
            var allGps = SDBInterface.GetAllGoldenPaths();
            if (allGps != null)
            {
                foreach (var gpList in allGps)
                {
                    var match = gpList.Value.FirstOrDefault(g => g.MissionId == missionId);
                    if (match != null && match.DisplayLvl > 0)
                    {
                        xp = (uint)(match.DisplayLvl * 1000);
                        break;
                    }
                }
            }
        }

        var sdbRewards = SDBInterface.GetMissionRewards(missionId);
        if (sdbRewards != null && sdbRewards.Count > 0)
        {
            var items = sdbRewards.Select(r => (r.ItemId == 142232 ? 10u : r.ItemId, (uint)r.Quantity)).ToList();
            return new CanonicalMissionReward(xp, items);
        }

        return new CanonicalMissionReward(xp, []);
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
        ClearMissionMapMarker(player, state);
        if (player.CharacterEntity?.ActiveMissionId == missionId)
        {
            player.CharacterEntity.ActiveMissionId = 0;
        }

        PersistMissionCheckpoints(player);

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
        var completed = player.CharacterEntity?.CompletedMissions ?? new HashSet<uint>();
        var activeId = player.CharacterEntity?.ActiveMissionId ?? 0;

        // Never spam 563 missions to the client!
        // Filter: only playable (non-achievement), uncompleted, not currently active missions.
        // Cap to safe batch of at most 6 missions (matching JobBoard UI slots).
        const int MaxJobBoardMissions = 6;
        var availableMissions = SDBInterface.GetMissions()
            .Where(m => m.IsAchievement == 0 && !completed.Contains(m.Id) && m.Id != activeId)
            .Take(MaxJobBoardMissions)
            .ToList();

        if (availableMissions.Count > 0)
        {
            var dataList = availableMissions.Select(m => new MissionsAvailableData
            {
                MissionId = m.Id,
                MissionAvailability = 1
            }).ToArray();

            controller.SendMissionsAvailable(player, entityTargetId, dataList);
            Logger.Information("Sent {Count} available uncompleted missions to player 0x{PlayerId:X16} (safe job board batch)", dataList.Length, player.PlayerId);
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

    internal void SetPlayerMissionForTesting(ulong playerId, PlayerMissionState state)
    {
        var map = _playerMissions.GetOrAdd(playerId, _ => new ConcurrentDictionary<uint, PlayerMissionState>());
        map[state.MissionId] = state;
    }

    /// <summary>Squad mates within this distance of a kill share its objective credit (approximation, see APPROXIMATION_REGISTER).</summary>
    public const float SquadKillShareRange = 250f;

    private void OnCharacterDied(CharacterDiedEvent evt)
    {
        var victim = evt.Target;
        if (victim is { IsPlayerControlled: true })
        {
            ResetWithoutDyingRows(victim);
            return;
        }

        if (victim == null)
        {
            return;
        }

        if (OnDirectedCharacterDied(victim))
        {
            return;
        }

        // Only advance kill-type objectives for the player who was last-attacker.
        // Use victim.LastAttacker to resolve the crediting player.
        INetworkPlayer creditPlayer = null;
        if (victim.LastAttacker != null)
        {
            foreach (var p in _shard.Clients.Values)
            {
                if (p.CharacterEntity != null && ReferenceEquals(p.CharacterEntity, victim.LastAttacker))
                {
                    creditPlayer = p;
                    break;
                }

                // Also check deployable owner
                if (victim.LastAttacker is DeployableEntity dep &&
                    p.CharacterEntity != null && ReferenceEquals(p.CharacterEntity, dep.Owner))
                {
                    creditPlayer = p;
                    break;
                }
            }
        }

        // QA 2026-10-09 (13.11): a kill counts for the killer, for every player who damaged the target and for the
        // killer's squad mates nearby (retail shared kill objectives within the squad). Before, only the last attacker
        // advanced (a squad mate on the same mission got nothing) and an unattributed death credited every player
        // of the shard.
        var credited = new System.Collections.Generic.List<INetworkPlayer>();
        void Credit(INetworkPlayer p)
        {
            if (p?.CharacterEntity != null && !credited.Contains(p))
            {
                credited.Add(p);
            }
        }

        if (creditPlayer != null)
        {
            Credit(creditPlayer);
        }

        foreach (var p in _shard.Clients.Values)
        {
            if (p.CharacterEntity != null && victim.DamageContributors.ContainsKey(p.CharacterEntity.EntityId))
            {
                Credit(p);
            }
        }

        foreach (var p in credited.ToArray())
        {
            var squadId = p.CharacterEntity.SquadId;
            if (squadId == 0)
            {
                continue;
            }

            foreach (var mate in _shard.Clients.Values)
            {
                if (mate.CharacterEntity != null && mate.CharacterEntity.SquadId == squadId &&
                    System.Numerics.Vector3.Distance(mate.CharacterEntity.Position, victim.Position) <= SquadKillShareRange)
                {
                    Credit(mate);
                }
            }
        }

        if (credited.Count == 0)
        {
            // no attribution at all (environment, script): players close to the death
            foreach (var p in _shard.Clients.Values)
            {
                if (p.CharacterEntity != null && System.Numerics.Vector3.Distance(p.CharacterEntity.Position, victim.Position) <= SquadKillShareRange)
                {
                    Credit(p);
                }
            }
        }

        var playersToCheck = credited.ToArray();

        foreach (var player in playersToCheck)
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
                    if (obj.Status == 1 && obj.Order == mission.CurrentStageOrder)
                    {
                        // PIN RECONSTRUCTION FIX (BUG-0079): only credit a kill objective when the
                        // thing that died is the thing the objective asks for. Previously ANY npc
                        // death advanced ANY kill-ish objective, so "Kill 5 Chosen Soldiers"
                        // progressed by shooting wildlife on the other side of the zone.
                        if ((IsKillObjective(obj.Title) || IsKillObjective(obj.Description)) &&
                            GetDirectedStep(mission.MissionId, mission.CurrentStageOrder) is not { Kind: DirectedStepKind.Fight } &&
                            (!MissionToZoneMap.ContainsKey(mission.MissionId) || IsVerifiedDungeonKillCounter(obj, victim)) &&
                            KillCreditMatchesObjective(obj.Title, obj.Description, victim))
                        {
                            AdvanceObjective(player, mission.MissionId, obj.ObjectiveIdx);
                            break;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0079): decides whether a victim satisfies a kill objective.
    /// When the objective text names an enemy faction, the victim has to belong to it; when it names
    /// none ("Clear the area"), any hostile kill counts, which is the old permissive behaviour kept
    /// deliberately so that objectives without a named target are not made impossible.
    /// </summary>
    internal static bool KillCreditMatchesObjective(string title, string description, CharacterEntity victim)
    {
        var text = ((title ?? string.Empty) + " " + (description ?? string.Empty)).ToLowerInvariant();
        if (text.Contains("ogrix") || text.Contains("agrievan") || text.Contains("executioner") || text.Contains("debris") || text.Contains("rubble"))
        {
            return false;
        }

        var wanted = ResolveTargetFactionGroup(title) ?? ResolveTargetFactionGroup(description);
        if (wanted == null)
        {
            return true;
        }

        var victimFaction = victim?.HostilityInfo.FactionId ?? 0u;
        if (victimFaction == 0)
        {
            return true;
        }

        var group = Combat.FactionHostility.GetFactionGroup(victimFaction);

        // Fail open on an unmapped faction: better to credit a kill we cannot classify than to
        // leave a player unable to finish a mission because of a gap in the faction table.
        if (group == Combat.FactionHostility.FactionGroup.Unknown)
        {
            return true;
        }

        return group == wanted.Value;
    }

    private static bool IsVerifiedDungeonKillCounter(ObjectiveProgress row, CharacterEntity victim)
    {
        var wanted = ResolveTargetFactionGroup(row.Title) ?? ResolveTargetFactionGroup(row.Description);
        return row.TargetCount > 1 && wanted.HasValue && victim != null && victim.HostilityInfo.FactionId != 0 &&
            Combat.FactionHostility.GetFactionGroup(victim.HostilityInfo.FactionId) == wanted.Value;
    }

    /// <summary>
    /// Maps the enemy named in an objective's text onto a faction group. Names are the ones the
    /// original objective strings actually use.
    /// </summary>
    internal static Combat.FactionHostility.FactionGroup? ResolveTargetFactionGroup(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lower = text.ToLowerInvariant();

        if (lower.Contains("chosen") || lower.Contains("ophanim") || lower.Contains("strifebringer"))
        {
            return Combat.FactionHostility.FactionGroup.Chosen;
        }

        if (lower.Contains("bandit") || lower.Contains("tanken") || lower.Contains("reaper") || lower.Contains("rebel") || lower.Contains("blackhat"))
        {
            return Combat.FactionHostility.FactionGroup.Bandit;
        }

        if (lower.Contains("aranha") || lower.Contains("wildlife") || lower.Contains("creature") || lower.Contains("fauna") || lower.Contains("melded"))
        {
            return Combat.FactionHostility.FactionGroup.Wildlife;
        }

        return null;
    }

    private static readonly Regex KillObjectiveRegex = new(
        @"\b(kill|kills|killed|killing|defeat|defeats|defeated|defeating|eliminate|eliminates|eliminated|eliminating|destroy|destroys|destroyed|destroying|clear|clears|cleared|clearing|exterminate|exterminates|exterminated|exterminating|slay|slays|slayed|slain|slaying|hunt|hunts|hunted|hunting|cull|culls|culled|culling|neutralize|neutralizes|neutralized|neutralizing|repel|repels|repelled|repelling|purge|purges|purged|purging|take\s+down|takes\s+down|taking\s+down|took\s+down|assassinate|assassinates|assassinated|assassinating|wipe\s+out|wipes\s+out|wiped\s+out|wiping\s+out)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex NonCombatPrefixRegex = new(
        @"^(talk|speak|report|deliver|return|rendezvous)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0079): "defend" used to sit in the kill-objective regex, so
    /// "Defend the Accord's Thumpers for 3 Minutes" (mission 473) completed the instant the player
    /// killed anything at all, anywhere. Defending is a timed objective: you have to survive the
    /// duration the objective itself names.
    /// </summary>
    internal static bool IsDefendObjective(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        return DefendObjectiveRegex.IsMatch(title);
    }

    /// <summary>
    /// Reads the defend duration out of the objective text, which states it in the original data
    /// ("Defend the Accord's Thumpers for 3 Minutes"). Falls back to three minutes.
    /// </summary>
    internal static uint GetDefendDurationMs(string title, string description)
    {
        foreach (var text in new[] { title, description })
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var minutes = DefendMinutesRegex.Match(text);
            if (minutes.Success && uint.TryParse(minutes.Groups[1].Value, out var m) && m > 0)
            {
                return m * 60_000u;
            }

            var seconds = DefendSecondsRegex.Match(text);
            if (seconds.Success && uint.TryParse(seconds.Groups[1].Value, out var s) && s > 0)
            {
                return s * 1_000u;
            }
        }

        return 180_000u;
    }

    // PIN RECONSTRUCTION FIX (BUG-0079): start time of each in-progress defend objective, keyed by
    // player / mission / objective. Evaluated as the player moves, which is when the server already
    // walks a player's active objectives.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(ulong PlayerId, uint MissionId, uint ObjectiveIdx), ulong> _defendTimers = new();

    private static readonly Regex DefendObjectiveRegex = new(
        @"\b(defend|defends|defended|defending|protect|protects|protected|protecting|hold|holds|holding)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DefendMinutesRegex = new(
        @"(\d+)\s*(?:minute|minutes|min|mins)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DefendSecondsRegex = new(
        @"(\d+)\s*(?:second|seconds|sec|secs)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static bool IsKillObjective(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        if (NonCombatPrefixRegex.IsMatch(title.Trim()))
        {
            return false;
        }

        return KillObjectiveRegex.IsMatch(title);
    }

    public void InitializePlayerMissions(INetworkPlayer player)
    {
        if (player?.CharacterEntity == null || !OwnsCheckpointPlayer(player))
        {
            return;
        }

        var character = player.CharacterEntity;
        if (!PrepareMissionCheckpointRestore(player, character) || !OwnsCheckpointLifetime(player, character))
        {
            return;
        }
        ApplyPendingInstanceArrivalAfterRestore(player);
        CompleteVerifiedReturnAfterRestore(player);
        RecordCheckpointOwner(player);

        var entityTargetId = player.CharacterEntity?.EntityId ?? player.PlayerId;
        var controller = Factory.Get<MissionAndMarkerController>();

        try
        {
            AssignDailyChallenges(player, DateTime.UtcNow);
            if (_shard != null)
            {
                ArcJobService.SendProviders(player, _shard);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Daily challenges not assigned for 0x{PlayerId:X16}", player.PlayerId);
        }

        // Register settlement Job Board map marker on the player's personal map markers (Copacabana Hub)
        if (player.CharacterEntity != null && (_shard?.ZoneId ?? 0) == 448)
        {
            const ulong jobBoardEncounterId = 3046;
            if (!player.CharacterEntity.HasMapMarker(jobBoardEncounterId))
            {
                var jobBoardPos = new Vector3(-377.0f, -455.0f, 434.0f);
                var jobBoardMarker = new PersonalMapMarkerData
                {
                    MarkerType = 292, // ARES Job Board (LocnameId 229229, IconId 448115)
                    TitleId = 229229, // "Job Requests"
                    Position = jobBoardPos,
                    HasDuration = 0,
                    EncounterId = new EntityId { Backing = 0 },
                    EncounterMarkerId = new EntityId { Backing = 0 }
                };
                player.CharacterEntity.AddMapMarker(jobBoardEncounterId, jobBoardMarker);
            }
        }

        // 1. If player already has active missions in memory, re-send them to client
        if (_playerMissions.TryGetValue(player.PlayerId, out var activeMissions) && activeMissions.Values.Any(m => SDBInterface.GetMission(m.MissionId)?.Frequency != 3))
        {
            foreach (var mission in activeMissions.Values)
            {
                if (mission.Status == 2)
                {
                    controller.SendMissionActivationAck(player, entityTargetId, mission.MissionId, success: 1, reason: 0);
                    controller.SendMissionStatusChanged(player, entityTargetId, mission.MissionId, status: 2);
                    foreach (var obj in mission.Objectives.Values.OrderBy(o => o.ObjectiveIdx))
                    {
                        controller.SendMissionObjectiveUpdated(player, entityTargetId, mission.MissionId, WireObjectiveIdx(obj), obj.Title, obj.ProgressText, obj.Status, obj.Percentage);
                    }
                    UpdateMissionMapMarker(player, mission);
                }
            }
            return;
        }

        // 2. Check if player has a saved active mission
        if (player.CharacterEntity?.ActiveMissionId > 0)
        {
            if (ActivateMission(player, player.CharacterEntity.ActiveMissionId))
            {
                return;
            }

            Logger.Warning("Failed to activate saved active mission {MissionId} for player 0x{PlayerId:X16}, clearing and falling back to tutorial",
                player.CharacterEntity.ActiveMissionId, player.PlayerId);
            player.CharacterEntity.ActiveMissionId = 0;
            PersistMissionCheckpoints(player);
        }

        // 3. Player has no active mission: intelligently find the next uncompleted mission and assign it!
        var nextMission = FindNextAvailableMission(player);
        if (nextMission.HasValue)
        {
            Logger.Information("Intelligently assigned uncompleted mission {MissionId} to player 0x{PlayerId:X16}", nextMission.Value, player.PlayerId);
            ActivateMission(player, nextMission.Value);
            player.SendDebugChat($"[MISSION] Mission active : Mission {nextMission.Value}");
        }
    }

    public uint? FindNextAvailableMission(INetworkPlayer player, uint? justCompletedMissionId = null)
    {
        if (player?.CharacterEntity == null)
        {
            return null;
        }

        var completed = player.CharacterEntity.CompletedMissions;
        var playerLevel = player.CharacterEntity.CurrentLevel;
        if (playerLevel == 0)
        {
            playerLevel = 1;
        }

        // 1. Tutorial Sequence (Copacabana Tutorial Chain)
        bool shouldCheckTutorial = !player.CharacterEntity.TutorialCompleted ||
            (justCompletedMissionId.HasValue && CopacabanaTutorialMissionChain.Contains(justCompletedMissionId.Value));

        if (shouldCheckTutorial)
        {
            foreach (var tutId in CopacabanaTutorialMissionChain)
            {
                if (!completed.Contains(tutId) && SDBInterface.GetMission(tutId) != null)
                {
                    return tutId;
                }
            }

            player.CharacterEntity.TutorialCompleted = true;
            System.Threading.Tasks.Task.Run(() => Data.LocalCharacterPersistence.SaveCharacterTutorialCompleted(player.CharacterId, true));
        }

        // 2. If just completed a mission in a MissionChain, advance to next mission in that specific chain
        if (justCompletedMissionId.HasValue)
        {
            var allChains = SDBInterface.GetAllMissionChains();
            if (allChains != null)
            {
                foreach (var chain in allChains)
                {
                    var list = chain.Value;
                    var foundIdx = list.FindIndex(mc => mc.MissionId == justCompletedMissionId.Value);
                    if (foundIdx >= 0)
                    {
                        for (int i = foundIdx + 1; i < list.Count; i++)
                        {
                            var candId = list[i].MissionId;
                            if (!completed.Contains(candId) && SDBInterface.GetMission(candId) != null)
                            {
                                return candId;
                            }
                        }
                    }
                }
            }
        }

        // 3. Check Mission Chain 23 (Copacabana Campaign)
        var chain23 = SDBInterface.GetMissionChains(23);
        if (chain23.Count > 0)
        {
            foreach (var mc in chain23.OrderBy(c => c.Order))
            {
                if (!completed.Contains(mc.MissionId) && SDBInterface.GetMission(mc.MissionId) != null)
                {
                    return mc.MissionId;
                }
            }
        }

        // 4. Check GoldenPath campaign chains in level order (124, 126, 127, 128, 129, 132)
        uint[] goldenChainIds = [124, 126, 127, 128, 129, 132];
        foreach (var chainId in goldenChainIds)
        {
            var goldenPath = SDBInterface.GetGoldenPath(chainId);
            foreach (var gp in goldenPath.OrderBy(g => g.Order))
            {
                if (playerLevel >= gp.LevelReq && !completed.Contains(gp.MissionId) && SDBInterface.GetMission(gp.MissionId) != null)
                {
                    return gp.MissionId;
                }
            }
        }

        // 5. Check any other Mission Chains in SDB
        var allMissionChains = SDBInterface.GetAllMissionChains();
        if (allMissionChains != null)
        {
            foreach (var chain in allMissionChains.OrderBy(c => c.Key))
            {
                foreach (var mc in chain.Value.OrderBy(c => c.Order))
                {
                    if (!completed.Contains(mc.MissionId) && SDBInterface.GetMission(mc.MissionId) != null)
                    {
                        return mc.MissionId;
                    }
                }
            }
        }

        // 6. Fallback: Any playable uncompleted mission
        // Round 8: never push bounties (category 0), dailies (frequency 3), live events (frequency 5) or the
        // developer/test rows of the SDB as the "next" mission.
        var anyPlayable = SDBInterface.GetMissions()
            .Where(m => m.IsAchievement == 0 && !completed.Contains(m.Id) && m.Id != player.CharacterEntity.ActiveMissionId)
            .Where(IsAutoProgressionCandidate)
            .OrderBy(m => m.Id)
            .FirstOrDefault();

        return anyPlayable?.Id;
    }

    private void AdvanceMissionProgression(INetworkPlayer player, uint completedMissionId)
    {
        var nextMissionId = FindNextAvailableMission(player, completedMissionId);
        if (nextMissionId.HasValue && nextMissionId.Value != completedMissionId)
        {
            Logger.Information("Player 0x{PlayerId:X16} advanced to next mission {NextId} after completing {CompletedId}",
                player.PlayerId, nextMissionId.Value, completedMissionId);
            ActivateMission(player, nextMissionId.Value);
            player.SendDebugChat($"[MISSION] Next mission assigned: Mission {nextMissionId.Value}");
        }
        else
        {
            Logger.Information("Player 0x{PlayerId:X16} has completed all currently available storyline missions!", player.PlayerId);
            player.SendDebugChat("[MISSION] Congratulations! All available missions for your level are completed.");
        }
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0079): completes "defend X for N minutes" objectives when the
    /// player has actually held out for the stated duration, instead of the old behaviour where the
    /// word "defend" was treated as a kill objective and one unrelated kill finished the stage.
    /// </summary>
    private void EvaluateDefendObjectives(INetworkPlayer player, IDictionary<uint, PlayerMissionState> missions)
    {
        var now = _shard?.CurrentTimeLong ?? 0;
        if (now == 0)
        {
            return;
        }

        foreach (var mission in missions.Values)
        {
            // Daily challenges ("Defend a Crashed LGV"...) complete through OnEncounterCompleted, never by a timer:
            // before this, idling 180 s anywhere completed daily 435.
            if (mission.Status != 2 || SDBInterface.GetMission(mission.MissionId)?.Frequency == 3)
            {
                continue;
            }

            foreach (var obj in mission.Objectives.Values)
            {
                if (obj.Status != 1 || obj.Order != mission.CurrentStageOrder || !IsDefendObjective(obj.Title))
                {
                    continue;
                }

                var key = (player.PlayerId, mission.MissionId, obj.ObjectiveIdx);

                // NPE 473 "Defend the Accord Thumpers": the defence happens at the ARES thumping site north of
                // Copacabana (waypoint 691, the mission's own glide target). Time only counts while the player is
                // there; leaving resets it, and Aranha waves attack the site every 45 s.
                // Any defend row with a waypoint (e.g. 633 "Defend the Accord Motor Pool", wp 718) is likewise held
                // on site.
                var siteWaypoint = mission.MissionId == 473 ? 691u : obj.WaypointId;
                if (siteWaypoint != 0 && player.CharacterEntity != null)
                {
                    var site = SDBInterface.GetMissionWaypointPosition(siteWaypoint, _shard.ZoneId);
                    if (site != Vector3.Zero)
                    {
                        if (Vector3.Distance(player.CharacterEntity.Position, site) > 80f)
                        {
                            _defendTimers.TryRemove(key, out _);
                            continue;
                        }

                        SpawnThumperSiteWave(player, key, site, now);
                    }
                }

                var startedAt = _defendTimers.GetOrAdd(key, now);
                var duration = GetDefendDurationMs(obj.Title, obj.Description);

                if (now < startedAt + duration)
                {
                    continue;
                }

                _defendTimers.TryRemove(key, out _);
                Logger.Information(
                    "Player 0x{PlayerId:X16} held defend objective {ObjIdx} of mission {MissionId} for {Duration}ms",
                    player.PlayerId,
                    obj.ObjectiveIdx,
                    mission.MissionId,
                    duration);
                CompleteObjective(player, mission.MissionId, obj.ObjectiveIdx);
            }
        }
    }

    private readonly ConcurrentDictionary<(ulong, uint, uint), ulong> _thumperSiteWaves = new();
    private readonly ConcurrentDictionary<(ulong, uint, uint), List<ulong>> _siteWaveMembers = new();

    private void SpawnThumperSiteWave(INetworkPlayer player, (ulong, uint, uint) key, Vector3 site, ulong now)
    {
        if (_thumperSiteWaves.TryGetValue(key, out var last) && now - last < 45_000)
        {
            return;
        }

        // The next wave only comes once the previous one is dead, and adds are scaled to the player's level:
        // stacking unscaled waves killed a level 11 character on the motor pool defence.
        if (_siteWaveMembers.TryGetValue(key, out var members) &&
            members.Any(id => _shard.Entities.TryGetValue(id, out var e) && e is CharacterEntity { CurrentHealth: > 0 }))
        {
            return;
        }

        _thumperSiteWaves[key] = now;
        var level = (byte)Math.Clamp(player.CharacterEntity?.CurrentLevel ?? 1u, 1u, 50u);
        uint[] wave = [245, 384, 245];
        var spawned = new List<ulong>();
        for (int i = 0; i < wave.Length; i++)
        {
            var angle = (2 * Math.PI * i) / wave.Length;
            var pos = new Vector3(site.X + (float)(Math.Cos(angle) * 25), site.Y + (float)(Math.Sin(angle) * 25), site.Z + 1f);
            var npc = _shard.EntityMan?.SpawnCharacter(wave[i], pos, null, false, level);
            if (npc != null)
            {
                spawned.Add(npc.EntityId);
            }
        }

        _siteWaveMembers[key] = spawned;

        Logger.Information("Defend objective: Aranha wave at {Site} for player 0x{PlayerId:X16}", site, player.PlayerId);
    }

    public void CheckWaypointProximity(INetworkPlayer player, System.Numerics.Vector3 playerPosition)
    {
        if (player == null || !_playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            return;
        }

        // Glider pads launch through their own client proximity ability (pad effect 7075 registers
        // RegisterClientProximity 793655 -> ability 37482, retail Copa pads 781736 -> 35181); the client reports
        // LocalProximityAbilitySuccess and AbilitySystem runs the authentic launch chain. No server-side auto-launch.

        EvaluateDefendObjectives(player, missions);
        EvaluateMeetObjectives(player, missions, playerPosition);

        foreach (var mission in missions.Values.Where(m => m.Status == 2 && GetDirectedStep(m.MissionId, m.CurrentStageOrder) != null).ToList())
        {
            CheckDirectedReach(player, playerPosition, mission);
        }

        foreach (var mission in missions.Values)
        {
            if (mission.Status != 2 || GetDirectedStep(mission.MissionId, mission.CurrentStageOrder) != null)
            {
                continue;
            }

            bool reached = false;
            const float MaxHorizontalDist = 50.0f; // 50m horizontal radius
            const float MaxVerticalDist = 35.0f;   // 35m vertical tolerance

            foreach (var obj in mission.Objectives.Values)
            {
                if (obj.Status == 1 && obj.Order == mission.CurrentStageOrder && obj.WaypointId > 0 && !IsNonProximityObjective(obj.Title, obj.Description))
                {
                    var waypoint = SDBInterface.GetMissionWaypoint(obj.WaypointId);
                    if (waypoint != null)
                    {
                        var waypointPos = SDBInterface.GetMissionWaypointPosition(obj.WaypointId, _shard?.ZoneId ?? 0);
                        float dx = playerPosition.X - waypointPos.X;
                        float dy = playerPosition.Y - waypointPos.Y;
                        float dz = Math.Abs(playerPosition.Z - waypointPos.Z);
                        float maxHoriz = (obj.WaypointId == 693 || (obj.Title ?? string.Empty).Contains("glider pad", StringComparison.OrdinalIgnoreCase)) ? 10.0f : MaxHorizontalDist;
                        float maxVert = (obj.WaypointId == 693 || (obj.Title ?? string.Empty).Contains("glider pad", StringComparison.OrdinalIgnoreCase)) ? 6.0f : MaxVerticalDist;
                        if ((dx * dx + dy * dy) <= (maxHoriz * maxHoriz) && dz <= maxVert)
                        {
                            Logger.Information("Player 0x{PlayerId:X16} reached Waypoint {WaypointId} for Mission {MissionId} Objective {ObjIdx}",
                                player.PlayerId, obj.WaypointId, mission.MissionId, obj.ObjectiveIdx);
                            AdvanceObjective(player, mission.MissionId, obj.ObjectiveIdx);
                            reached = true;
                            break;
                        }
                    }
                }
            }

            // If no waypoint in current stage was reached, check if the current active stage has NO waypoints
            // (e.g. stage 0 intro/movement task) but player has already moved to the NEXT stage's waypoint
            if (!reached)
            {
                bool currentStageHasWaypoint = mission.Objectives.Values
                    .Any(o => o.Order == mission.CurrentStageOrder && o.WaypointId > 0);

                // Instance missions (743 Razorwind): a later row's waypoint belongs to the instance zone; its position
                // resolved in the open world must not skip the briefing or the "Enter Instance" row (BUG-0110).
                bool outsideMissionInstance = MissionToZoneMap.TryGetValue(mission.MissionId, out var missionZone) && _shard?.ZoneId != missionZone;
                if (!currentStageHasWaypoint && !outsideMissionInstance)
                {
                    var nextStageObjs = mission.Objectives.Values
                        .Where(o => o.Order > mission.CurrentStageOrder && o.WaypointId > 0 && !IsNonProximityObjective(o.Title, o.Description))
                        .OrderBy(o => o.Order)
                        .ToList();

                    if (nextStageObjs.Count > 0)
                    {
                        var currentStageObjs = mission.Objectives.Values
                            .Where(o => o.Order == mission.CurrentStageOrder && o.Status == 1)
                            .ToList();

                        bool canAutoAdvanceCurrentStage = currentStageObjs.All(cur => !IsNonProximityObjective(cur.Title, cur.Description));
                        if (canAutoAdvanceCurrentStage)
                        {
                            var nextObj = nextStageObjs.First();
                            var waypoint = SDBInterface.GetMissionWaypoint(nextObj.WaypointId);
                            if (waypoint != null)
                            {
                                var waypointPos = SDBInterface.GetMissionWaypointPosition(nextObj.WaypointId, _shard?.ZoneId ?? 0);
                                float dx = playerPosition.X - waypointPos.X;
                                float dy = playerPosition.Y - waypointPos.Y;
                                float dz = Math.Abs(playerPosition.Z - waypointPos.Z);
                                if ((dx * dx + dy * dy) <= (MaxHorizontalDist * MaxHorizontalDist) && dz <= MaxVerticalDist)
                                {
                                    Logger.Information("Player 0x{PlayerId:X16} reached next stage Waypoint {WaypointId} for Mission {MissionId}; auto-advancing un-waypointed prerequisite stage {Stage}",
                                        player.PlayerId, nextObj.WaypointId, mission.MissionId, mission.CurrentStageOrder);

                                    foreach (var curObj in currentStageObjs)
                                    {
                                        AdvanceObjective(player, mission.MissionId, curObj.ObjectiveIdx);
                                    }

                                    player.SendChat($"[A.E.R.O.] Reached waypoint for: {nextObj.Title}", ChatChannel.SinMessenger);
                                    AdvanceObjective(player, mission.MissionId, nextObj.ObjectiveIdx);
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>Round 9: number of daily challenges offered per UTC day (DailyPanel.lua lists what the server sends).</summary>
    public const int DailyChallengeCount = 5;

    [ThreadStatic]
    private static bool _secondaryActivation;

    /// <summary>
    /// Round 26 (MISSION_NATURAL_AUDIT): dailies no game system can complete in this build, kept out of the rotation:
    /// 437/440/441 are paid by depositing Crystite Resonators into an outpost's power (client UIQuery layout
    /// TRANSFER_MERITS, 20 MW per resonator) - outpost power is not implemented; 7 needs Accord chemistry-set props that
    /// no zone spawns. They were handed out (437/440/441 on 2026-10-24) and could never be finished.
    /// </summary>
    internal static readonly HashSet<uint> UncompletableDailies = [7, 437, 440, 441];

    /// <summary>Round 9: the day's daily challenges - SDB missions with frequency 3, rotated per UTC day.</summary>
    public static List<uint> GetDailyChallengeIds(DateTime utcNow)
    {
        var all = SDBInterface.GetMissions()
            .Where(m => m.IsAchievement == 0 && m.Frequency == 3 && SDBInterface.GetMissionObjectives(m.Id).Count > 0 &&
                        !UncompletableDailies.Contains(m.Id) &&
                        // Round 25 (spawn.full_audit): dailies whose waypoints sit in map chunks shipped by no zone of this
                        // build (753 Tunnel Defense, 787 Muck Raking) cannot be placed or completed: never hand them out.
                        SDBInterface.GetMissionObjectives(m.Id).All(o => o.WaypointId == 0 || SDBInterface.IsWaypointPlaceable(o.WaypointId)))
            .Select(m => m.Id).OrderBy(id => id).ToList();
        if (all.Count <= DailyChallengeCount)
        {
            return all;
        }

        int day = (int)(utcNow.Date - new DateTime(2000, 1, 1)).TotalDays;
        return Enumerable.Range(0, DailyChallengeCount).Select(i => all[((day * DailyChallengeCount) + i) % all.Count]).ToList();
    }

    /// <summary>
    /// Round 9: resets yesterday's dailies, tracks today's set (without replacing the campaign mission shown as
    /// active) and tells the client (SetClientDailyInfo: seconds until the 00:00 UTC reset + mission ids).
    /// </summary>
    public void AssignDailyChallenges(INetworkPlayer player, DateTime utcNow)
    {
        if (player?.CharacterEntity == null)
        {
            return;
        }

        var ids = GetDailyChallengeIds(utcNow);
        string today = Shared.Common.Economy.EconomyLedger.Today(utcNow);
        var ledger = Shared.Common.Economy.EconomyLedger.Get(player.CharacterId);
        if (ledger.DailyChallengeDay != today)
        {
            foreach (var m in SDBInterface.GetMissions().Where(m => m.Frequency == 3))
            {
                player.CharacterEntity.CompletedMissions.Remove(m.Id);
            }

            Shared.Common.Economy.EconomyLedger.Update(player.CharacterId, e => e.DailyChallengeDay = today);
        }

        _secondaryActivation = true;
        try
        {
            foreach (var id in ids)
            {
                if (!player.CharacterEntity.CompletedMissions.Contains(id) && GetPlayerMission(player.PlayerId, id)?.Status != 2)
                {
                    ActivateSecondaryMission(player, id);
                }
            }
        }
        finally
        {
            _secondaryActivation = false;
        }
        uint secondsLeft = (uint)(utcNow.Date.AddDays(1) - utcNow).TotalSeconds;
        if (player.NetChannels != null && player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(new SetClientDailyInfo { Unk1 = secondsLeft, Unk2 = ids.Select(i => (int)i).ToArray() }, player.CharacterEntity.EntityId);
        }
    }

    // Round 9: story NPCs spawned on this shard, by monster id.
    private readonly ConcurrentDictionary<uint, CharacterEntity> _missionNpcs = new();
    private readonly ConcurrentDictionary<(ulong, uint, uint), bool> _meetHints = new();

    /// <summary>
    /// Round 9: "Meet with X" objectives. The named NPC is placed at the outpost the text names (MissionNpcs); walking
    /// up to them completes the objective. A player in another zone is told where to go.
    /// </summary>
    private void EvaluateMeetObjectives(INetworkPlayer player, IDictionary<uint, PlayerMissionState> missions, Vector3 playerPosition)
    {
        foreach (var mission in missions.Values.Where(m => m.Status == 2).ToList())
        {
            foreach (var obj in mission.Objectives.Values.Where(o => o.Status == 1 && o.Order == mission.CurrentStageOrder).ToList())
            {
                var npc = MissionNpcs.Resolve(obj);
                if (npc == null)
                {
                    continue;
                }

                if ((_shard?.ZoneId ?? 0) != npc.ZoneId)
                {
                    if (_meetHints.TryAdd((player.PlayerId, mission.MissionId, obj.ObjectiveIdx), true))
                    {
                        player.SendChat($"[A.E.R.O.] {obj.Title}: go to {npc.Place}.", ChatChannel.SinMessenger);
                    }

                    continue;
                }

                var entity = EnsureMissionNpc(npc);
                if (entity == null)
                {
                    continue;
                }

                if (_meetHints.TryAdd((player.PlayerId, mission.MissionId, obj.ObjectiveIdx), true))
                {
                    player.SendChat($"[A.E.R.O.] {obj.Title}: they are waiting at {npc.Place}.", ChatChannel.SinMessenger);
                }

                var d = entity.Position - playerPosition;
                if ((d.X * d.X) + (d.Y * d.Y) <= MissionNpcs.MeetRadius * MissionNpcs.MeetRadius && Math.Abs(d.Z) <= 6f)
                {
                    AdvanceObjective(player, mission.MissionId, obj.ObjectiveIdx);
                }
            }
        }
    }

    private CharacterEntity EnsureMissionNpc(MissionNpcs.Npc npc)
    {
        if (_missionNpcs.TryGetValue(npc.MonsterId, out var existing) && _shard.Entities.ContainsKey(existing.EntityId))
        {
            return existing;
        }

        if (npc.RetailPosition is { } retailPos && _shard?.EntityMan != null)
        {
            var placed = _shard.EntityMan.SpawnCharacter(npc.MonsterId, retailPos);
            if (placed != null)
            {
                _missionNpcs[npc.MonsterId] = placed;
            }

            return placed;
        }

        if (_shard?.EntityMan == null || _shard.Outposts == null || !_shard.Outposts.TryGetValue(npc.ZoneId, out var outposts) || !outposts.TryGetValue(npc.OutpostId, out var outpost))
        {
            return null;
        }

        Vector3 basePos;
        try
        {
            basePos = outpost.RandomSpawnPoint.Position;
        }
        catch (ArgumentOutOfRangeException)
        {
            basePos = outpost.Position;
        }
        var pos = basePos + new Vector3(3f, 0f, 0f);
        var ground = _shard.Physics?.GetGroundHeight(pos);
        if (ground.HasValue)
        {
            pos.Z = ground.Value + 0.5f;
        }

        var entity = _shard.EntityMan.SpawnCharacter(npc.MonsterId, pos);
        if (entity != null)
        {
            _missionNpcs[npc.MonsterId] = entity;
        }

        return entity;
    }

    /// <summary>Round 9: tracks a mission (daily, bounty) without replacing the campaign mission.</summary>
    public bool ActivateSecondaryMission(INetworkPlayer player, uint missionId)
    {
        bool previous = _secondaryActivation;
        _secondaryActivation = true;
        try
        {
            return ActivateMission(player, missionId);
        }
        finally
        {
            _secondaryActivation = previous;
        }
    }

    /// <summary>
    /// Round 9: an encounter finished (world event, instance). Advances active objectives whose text names it:
    /// "Complete a Crashed LGV event", "Complete the Melding Tornado encounter", "Complete X Zone Events"...
    /// </summary>
    public void OnEncounterCompleted(INetworkPlayer player, params string[] keywords)
    {
        if (player == null || !_playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            return;
        }

        foreach (var mission in missions.Values.Where(m => m.Status == 2).ToList())
        {
            foreach (var obj in mission.Objectives.Values.Where(o => o.Status == 1 && o.Order == mission.CurrentStageOrder).ToList())
            {
                var text = (obj.Title + " " + obj.Description).ToLowerInvariant();
                bool generic = text.Contains("zone event") || text.Contains("dynamic event") || text.Contains("world event");
                if (generic || keywords.Any(k => text.Contains(k)))
                {
                    AdvanceObjective(player, mission.MissionId, obj.ObjectiveIdx);
                }
            }
        }
    }

    /// <summary>Round 8: developer/test missions and repeatables never offered by automatic progression.</summary>
    /// <summary>
    /// Never handed out by the auto-progression fallback. Round 26 (MISSION_NATURAL_AUDIT): 489 Blackwater Anomaly
    /// (siphons), 493 Parasite Sample (Nautilus Research Facility), 503 Shake Off the Crash, 744 Open the Vaults (laser
    /// tubes), 809 Lair Sweep (hisser hives), 822 Liberator (pre-838 Bathsheba rescue, no waypoint/instance) and
    /// 865 Research Parts have no content in this build: no giver, chain,
    /// golden path, job board or bounty offers them, and no game event can complete them.
    /// </summary>
    internal static readonly HashSet<uint> NonProgressionMissionIds = [8, 13, 14, 489, 493, 500, 501, 503, 504, 590, 744, 809, 813, 814, 822, 857, 859, 865];

    internal static bool IsAutoProgressionCandidate(StaticDB.Records.clientmissions.Mission m)
        => m.Category != 0 && m.Frequency != 3 && m.Frequency != 5 && !NonProgressionMissionIds.Contains(m.Id);

    /// <summary>Round 8: first count greater than one written in an objective text ("Kill 5 Chosen Grunts").</summary>
    internal static uint? ParseObjectiveCount(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (Match m in Regex.Matches(text, @"(?<![{\d])(\d{1,3}(?:,\d{3})?)(?![}\d])"))
        {
            if (uint.TryParse(m.Groups[1].Value.Replace(",", string.Empty), out var n) && n > 1 && n <= 10000)
            {
                return n;
            }
        }

        return null;
    }

    /// <summary>
    /// Round 8: re-checks the active stage after a level-up so level-gated objectives ("Reach Level Req (30)")
    /// complete when the player gets there, not only when the stage starts.
    /// </summary>
    public void OnPlayerLevelChanged(INetworkPlayer player)
    {
        if (player == null || !_playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            return;
        }

        foreach (var mission in missions.Values.Where(m => m.Status == 2).ToList())
        {
            foreach (var obj in mission.Objectives.Values.Where(o => o.Status == 1 && o.Order == mission.CurrentStageOrder).ToList())
            {
                if (IsInternalScriptObjective(obj, player))
                {
                    AdvanceObjective(player, mission.MissionId, obj.ObjectiveIdx);
                }
            }
        }
    }

    public bool IsInstanceZone(uint zoneId) => global::GameServer.Systems.World.ShardHost.InstanceZones.Contains(zoneId) || ZoneToMissionMap.ContainsKey(zoneId);
    public uint? GetMissionForZone(uint zoneId) => ZoneToMissionMap.TryGetValue(zoneId, out var mId) ? mId : null;
    public uint? GetZoneForMission(uint missionId) => MissionToZoneMap.TryGetValue(missionId, out var zId) ? zId : null;

    /// <summary>
    /// Connects zone transitions to story mission progression:
    /// - Entering an instance zone completes pre-instance deployment/travel/briefing objectives and activates in-dungeon objectives.
    /// - Returning to an open-world zone (448/1030/162) completes "Return" / "Escape" objectives ONLY if the instance boss was defeated.
    /// </summary>
    public void OnPlayerEnteredZone(INetworkPlayer player, uint zoneId)
    {
        if (player == null)
        {
            return;
        }

        if (zoneId is 448 or 1030 or 162 && player.CurrentZone?.ID == zoneId && _shard.ZoneId == zoneId &&
            ReferenceEquals(player.AssignedShard, _shard) && ReferenceEquals(player.CharacterEntity?.Shard, _shard) &&
            ReferenceEquals(_shard.Missions, this) && _shard.Clients.Values.Any(current => ReferenceEquals(current, player)))
        {
            _pendingReturnArrivals[player.PlayerId] = (player, player.CharacterEntity, zoneId);
        }

        if (ZoneToMissionMap.TryGetValue(zoneId, out var missionId))
        {
            if (!OwnsInstanceArrival(player, zoneId) || DeferFreshInstanceArrival(player, zoneId))
            {
                return;
            }

            ApplyMappedInstanceArrival(player, missionId);
        }
        else if (zoneId is 448 or 1030 or 162)
        {
            CompleteVerifiedReturnAfterRestore(player);
        }
    }

    private void ApplyMappedInstanceArrival(INetworkPlayer player, uint missionId)
    {
        var completed = player.CharacterEntity.CompletedMissions;
        var missions = _playerMissions.GetOrAdd(player.PlayerId, _ => new ConcurrentDictionary<uint, PlayerMissionState>());
        if (!missions.ContainsKey(missionId) && !completed.Contains(missionId))
        {
            ActivateMission(player, missionId);
        }

        if (!missions.TryGetValue(missionId, out var mission) || mission.Status != 2)
        {
            return;
        }

        // Only the exact return-only compatibility rows may fast-forward. All other
        // entries authorize the currently active transport snapshot, never level/NPC gates.
        int iterations = missionId is 506 or 502 ? 3 : missionId is 747 or 1010 ? 2 : 1; // two consecutive entry rows (747 hideout, 1010 dropship + deploy)
        for (int i = 0; i < iterations && mission.Status == 2; i++)
        {
            var snapshot = mission.Objectives.Values.Where(row => row.Status == 1 && row.Order == mission.CurrentStageOrder).ToList();
            var authorized = snapshot.Where(row => IsBoundDungeonEntry(missionId, row) || IsReturnOnlyEntryCompatibility(missionId, row)).ToList();
            if (authorized.Count == 0)
            {
                break;
            }

            foreach (var row in authorized)
            {
                CompleteObjective(player, missionId, row.ObjectiveIdx);
            }
        }

        if (_playerMissions.TryGetValue(player.PlayerId, out var arrivedMissions) && arrivedMissions.TryGetValue(missionId, out var arrived))
        {
            OnDirectedStageActivated(player, arrived);
        }
    }

    /// <summary>A name-only callback cannot prove encounter identity, death or participation.</summary>
    public void OnInstanceEncounterWon(INetworkPlayer player, uint zoneId, string bossName)
    {
        Logger.Warning("Unverified name-only instance victory rejected for zone {ZoneId} boss {BossName}", zoneId, bossName);
    }

    internal static bool IsPreInstanceBriefingObjective(string title, string description)
    {
        if (IsInstanceCombatObjective(title, description))
        {
            return false;
        }

        var text = ((title ?? string.Empty) + " " + (description ?? string.Empty)).ToLowerInvariant();
        return text.Contains("meet with") ||
               text.Contains("speak with") ||
               text.Contains("speak to") ||
               text.Contains("report to") ||
               text.Contains("check in with") ||
               text.Contains("talk to") ||
               text.Contains("reach level") ||
               text.Contains("explore ares jobs") ||
               text.Contains("interact with") ||
               text.Contains("landing beacon") ||
               text.Contains("activate devil's tusk sensor") ||
               text.Contains("see chief engineer");
    }

    internal static bool IsInstanceEntryObjective(string title, string description)
    {
        if (IsInstanceCombatObjective(title, description))
        {
            return false;
        }

        var text = ((title ?? string.Empty) + " " + (description ?? string.Empty)).ToLowerInvariant();
        return text.Contains("enter the instance") ||
               text.Contains("enter instance") ||
               text.Contains("load into instance") ||
               text.Contains("take transport") ||
               text.Contains("take the transport") ||
               text.Contains("take dropship") ||
               text.Contains("board the dropship") ||
               text.Contains("board dropship") ||
               text.Contains("board transport") ||
               text.Contains("wait to deploy") ||
               text.Contains("waiting for mission transport") ||
               text.Contains("deploy to") ||
               text.Contains("travel to") ||
               text.Contains("proceed to") ||
               text.Contains("go to") ||
               text.Contains("infiltrate") ||
               text.Contains("enter the facility") ||
               text.Contains("head towards") ||
               text.Contains("head to") ||
               text.Contains("get to");
    }

    internal static bool IsInstanceCombatObjective(string title, string description)
    {
        var text = ((title ?? string.Empty) + " " + (description ?? string.Empty)).ToLowerInvariant();
        if (text.Contains("return") || text.Contains("escape") || text.Contains("retreat") || text.Contains("debrief"))
        {
            return false;
        }

        return IsKillObjective(title) ||
               IsKillObjective(description) ||
               text.Contains("defeat") ||
               text.Contains("kill") ||
               text.Contains("destroy") ||
               text.Contains("clear") ||
               text.Contains("boss") ||
               text.Contains("eliminate") ||
               text.Contains("survive") ||
               text.Contains("complete mission inside instance") ||
               text.Contains("complete mission in instance") ||
               text.Contains("complete mission") ||
               text.Contains("mission final victory") ||
               text.Contains("follow fuller") ||
               text.Contains("rescue oilspill") ||
               text.Contains("safehouse") ||
               text.Contains("bandit cave") ||
               text.Contains("prisonbreak") ||
               text.Contains("ogrix") ||
               text.Contains("agrievan") ||
                text.Contains("executioner") ||
               text.Contains("defend") ||
               text.Contains("security") ||
               text.Contains("assault") ||
               text.Contains("fight") ||
               text.Contains("repel") ||
               text.Contains("neutralize") ||
               text.Contains("overcome");
    }

    internal static bool IsInstanceReturnObjective(string title, string description)
    {
        if (IsInstanceCombatObjective(title, description))
        {
            return false;
        }

        var text = ((title ?? string.Empty) + " " + (description ?? string.Empty)).ToLowerInvariant();
        return text.Contains("return") ||
               text.Contains("escape") ||
               text.Contains("retreat") ||
               text.Contains("leave") ||
               text.Contains("debrief") ||
               text.Contains("report to") ||
               text.Contains("back to") ||
               text.Contains("new eden") ||
               text.Contains("copacabana") ||
               text.Contains("trans-hub") ||
               text.Contains("shanty town") ||
               text.Contains("sunken harbor") ||
               text.Contains("dredge") ||
               text.Contains("fob sagan") ||
               text.Contains("andreev");
    }

    public static bool IsNonProximityObjective(string title, string description)
    {
        var t = (title ?? string.Empty).ToLowerInvariant();
        var d = (description ?? string.Empty).ToLowerInvariant();

        // 849 "Reputation Reward unlocked: LGV" (wp 778, "Claim your LGV from Supply Officer Cross"): the officer has
        // no surviving placement, so the claim is made at his waypoint; "unlocked" here is not an unlock action.
        if (t.StartsWith("reputation reward unlocked"))
        {
            return false;
        }

        // Action verbs disqualify proximity completion
        return t.Contains("unlock") || d.Contains("unlock") ||
               t.Contains("equip") || d.Contains("equip") ||
               t.Contains("purchase") || d.Contains("purchase") ||
               t.Contains("craft") || d.Contains("craft") ||
               t.Contains("press 'e'") || d.Contains("press 'e'") ||
               t.Contains("interface with") || d.Contains("interface with") ||
               t.Contains("interact with") || d.Contains("interact with") ||
               t.Contains("interfacing") || d.Contains("interfacing") ||
               t.Contains("learn how to interact") ||
               t.Contains("kill") || d.Contains("kill") ||
               t.Contains("defeat") || d.Contains("defeat") ||
               t.Contains("destroy") || d.Contains("destroy") ||
               t.Contains("salvage") || d.Contains("salvage") ||
               t.Contains("hack") || d.Contains("hack") ||
               t.Contains("repair") || d.Contains("repair") ||
               t.Contains("defend") || d.Contains("defend") ||
               t.Contains("survive") || d.Contains("survive");
    }

    public static bool IsInternalScriptObjective(ObjectiveProgress obj, INetworkPlayer player = null)
    {
        if (obj == null || IsInstanceCombatObjective(obj.Title, obj.Description))
        {
            return false;
        }

        var t = (obj.Title ?? string.Empty).ToLowerInvariant();
        var d = (obj.Description ?? string.Empty).ToLowerInvariant();

        if (t.Contains("learn how to interact"))
        {
            return true;
        }

        // Round 9: "Meet with Lieutenant Draper", "Speak to Corporal Platt", "Report to Commander Harrelson"... The story
        // NPCs exist in the SDB but no retail placement data survives, so an un-waypointed briefing step would block
        // the golden path forever. It is treated as a dialog step and advances by itself.
        // 837 "Sergeant Hammer" / "Meet with Sergeant Hammer in Thump Dump", 810 "See Chief Engineer Mullen": the verb can be in the description only
        // ("rendezvous" excluded there: 837's "Rendezvous with Kara at the Safehouse" is an instance entry).
        if (obj.WaypointId == 0 && (Regex.IsMatch(t, @"^(meet|speak|talk|report|check in|rendezvous)\b") ||
                                    Regex.IsMatch(d, @"^(meet|speak|talk|report|check in|see)\b")) && MissionNpcs.Resolve(obj) == null)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(t) && string.IsNullOrWhiteSpace(d) && obj.WaypointId == 0 && obj.HasUiPopup == 0)
        {
            return true;
        }

        // 1045 "Landing Beacon | Activate Devil's Tusk Sensor Array Beacon": no waypoint and no beacon placement
        // survive (BUG-0124, APPROXIMATION); the pre-instance step advances by itself.
        if (obj.WaypointId == 0 && t.StartsWith("landing beacon") && d.Contains("devil's tusk"))
        {
            return true;
        }

        // Script bookkeeping rows (837 "Hidden Mission Complete", no description, no target).
        if (obj.WaypointId == 0 && t.StartsWith("hidden mission complete"))
        {
            return true;
        }

        // Closing flavour rows without a target (849 "Enjoy Your New Ride!" / "Congratulations!").
        if (obj.WaypointId == 0 && (d.StartsWith("congratulations") || t.StartsWith("enjoy your")))
        {
            return true;
        }

        if (d.Contains("dialog delay") || t.Contains("dialog delay") || t.Contains("dialog timing delay") ||
            d.StartsWith("calldowntraining") ||
            d.Equals("ares training complete", StringComparison.OrdinalIgnoreCase) ||
            d.Equals("hidden mission complete", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Round 8: every level gate of the golden path ("Reach Level Req (30)", "Reach Level 11",
        // "Explore ARES Jobs and Response Requests to Reach Level 17", "Reach Level Requirement (20)").
        if (d.Contains("reach level") || t.Contains("reach level") || t.Contains("level req"))
        {
            var playerLevel = player?.CharacterEntity?.CurrentLevel ?? 1;
            int req = 20;
            var match = System.Text.RegularExpressions.Regex.Match(t + " " + d, @"\b(\d+)\b");
            if (match.Success && int.TryParse(match.Groups[1].Value, out var parsedReq))
            {
                req = parsedReq;
            }
            if (playerLevel >= req)
            {
                return true;
            }
        }

        return false;
    }

    private const long UiEventActivationGraceMs = 2000;

    [ThreadStatic]
    private static bool _inUiEvent;

    [ThreadStatic]
    private static bool _inClientReceipt;

    [ThreadStatic]
    private static bool _inSecondaryEquip;

    public void HandleClientUIReceipt(INetworkPlayer player, string uiEvent)
    {
        var previous = _inClientReceipt;
        _inClientReceipt = true;
        try
        {
            HandleClientUIEvent(player, uiEvent);
        }
        finally
        {
            _inClientReceipt = previous;
        }
    }

    public void HandleGearEquipped(INetworkPlayer player, int loadoutId, global::GameServer.Data.LoadoutSlotType slot, ulong itemGuid)
    {
        EvaluateLoadoutTutorialEquip(player, loadoutId, slot, itemGuid);
        var loadout = player?.CharacterEntity?.CurrentLoadout;
        // A primary/ability change, unequip, or edit to an inactive loadout does not
        // satisfy prod-1962 ScriptedTutorial's weapon slotIndex == 2 condition.
        var reference = player?.Inventory?.GetLoadoutReferenceData(loadoutId);
        var verifiedSecondary = slot == global::GameServer.Data.LoadoutSlotType.Secondary && itemGuid != 0 &&
            loadout?.LoadoutID == loadoutId && player.Inventory != null &&
            player.Inventory.TryGetItem(itemGuid, out var item) &&
            global::GameServer.Data.CharacterInventory.SlotAccepts(slot, item.SdbId) &&
            loadout.SlottedItems.TryGetValue(slot, out var equippedId) && equippedId == item.SdbId &&
            reference != null && reference.SlottedItemsPvE.TryGetValue(slot, out var savedId) && savedId == item.SdbId;
        var previous = _inSecondaryEquip;
        _inSecondaryEquip = verifiedSecondary;
        try
        {
            HandleClientUIEvent(player, "equip_item");
            HandleClientUIEvent(player, "slot_gear");
        }
        finally
        {
            _inSecondaryEquip = previous;
        }
    }

    /// <summary>Client RE (0xced755/0xced79a): the wire index is the 0-based position in the mission's SDB objective list
    /// (an index >= count is refused with "Could not find objectives for Mission N"). Server keys are 1-based.</summary>
    internal static uint WireObjectiveIdx(ObjectiveProgress obj) => obj.ObjectiveIdx > 0 ? obj.ObjectiveIdx - 1 : 0;

    public void HandleClientUIEvent(INetworkPlayer player, string uiEvent)
    {
        if (player == null || string.IsNullOrWhiteSpace(uiEvent) || !_playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            return;
        }

        var lower = uiEvent.ToLowerInvariant();
        // Release round 12 (real-client run): completing mission 469 at the SIN uplink activated 425 inside this loop,
        // and the same 'interact' / 'sin_uplink' events then ticked 425's garage objectives. Only missions that were
        // already engaged before this action (activated more than 2 s ago) may react to a UI event.
        var now = Environment.TickCount64;
        var wasInUiEvent = _inUiEvent;
        _inUiEvent = true;
        try
        {
            HandleClientUIEventCore(player, uiEvent, missions, lower, now);
        }
        finally
        {
            _inUiEvent = wasInUiEvent;
        }
    }

    private void HandleClientUIEventCore(INetworkPlayer player, string uiEvent, System.Collections.Concurrent.ConcurrentDictionary<uint, PlayerMissionState> missions, string lower, long now)
    {
        foreach (var mission in missions.Values.Where(m => m.Status == 2 && (m.ActivatedAtMs == 0 || now - m.ActivatedAtMs >= UiEventActivationGraceMs)).ToList())
        {
            if (mission.Status != 2)
            {
                continue;
            }

            // One player action (a terminal interaction raises a burst of 3-8 UI events) advances a mission by at
            // most one stage: mission 472's SIN Server Core terminal used to complete five stages at once.
            if (_actionBurst.Value is { } burst && burst.Contains((player.PlayerId, mission.MissionId)))
            {
                continue;
            }

            // These tutorial actions have authoritative server counterparts. UI
            // receipt text alone cannot prove a terminal target or equipment change.
            if (_inClientReceipt && (mission.MissionId == 425 || mission.MissionId == 469 || mission.MissionId == 636))
            {
                continue;
            }
            foreach (var obj in mission.Objectives.Values)
            {
                if (obj.Status == 1 && obj.Order == mission.CurrentStageOrder)
                {
                    var objTitle = (obj.Title ?? string.Empty).ToLowerInvariant();
                    var objDesc = (obj.Description ?? string.Empty).ToLowerInvariant();

                    // prod-1962 mission475 route steps reference waypoints487..492.
                    // "Use jumpjets to navigate" describes how to travel; a jumpjet
                    // event or UI receipt cannot prove arrival. Proximity owns these steps.
                    if (mission.MissionId == 475 && obj.Order > 0 && obj.WaypointId != 0)
                    {
                        continue;
                    }

                    if (mission.MissionId == 425)
                    {
                        if (obj.Order < 2 && lower != "terminal_garage" && lower != "garage")
                        {
                            continue;
                        }
                        if (obj.Order == 2 && (!_inSecondaryEquip || (lower != "equip_item" && lower != "slot_gear")))
                        {
                            continue;
                        }
                    }

                    // These tutorial missions require the uplink, not any nearby terminal.
                    // EndInteractionCommand emits the specific events for SIN deployables.
                    if ((mission.MissionId == 469 || mission.MissionId == 636) &&
                        lower != "sin_uplink" && lower != "sin_tower" && lower != "terminal_sin")
                    {
                        continue;
                    }

                    // Opening a menu is not an equipment change. SlotGearRequest emits
                    // these events only after the inventory accepted the operation.
                    // Keep this guard before generic garage/interaction keyword matching.
                    if ((objTitle.Contains("equip") || objDesc.Contains("equip")) &&
                        lower != "equip_item" && lower != "slot_gear")
                    {
                        continue;
                    }

                    // Location rows ("Enter/Exit/Reach ..." with a waypoint) are owned by proximity: a terminal
                    // interaction must not complete them (mission 472: one SIN Server Core interaction used to
                    // cascade through "Enter the SIN Server Core", "Exit the SIN Server Room/Control Room/Core").
                    if (obj.WaypointId != 0 &&
                        (objTitle.StartsWith("enter ") || objTitle.StartsWith("exit ") || objTitle.StartsWith("reach ") ||
                         objTitle.StartsWith("go to ") || objTitle.StartsWith("travel ")))
                    {
                        continue;
                    }

                    // "Interact with Door Controls" (508) needs an actual door authorization terminal, not any terminal.
                    if ((objTitle.Contains("door control") || objDesc.Contains("door control")) && lower != "door_opened")
                    {
                        continue;
                    }

                    bool matches = false;
                    // 867: repair rows ("Access Repair Interface at Battleframe Garage", "Repair your Gear") need a
                    // real repair request; opening the garage must not complete them.
                    var isGearRepairRow = objTitle.Contains("repair interface") || objDesc.Contains("repair interface") ||
                                          objTitle.Contains("repair your gear") || objDesc.Contains("repair your gear");
                    if (isGearRepairRow != lower.StartsWith("repair"))
                    {
                        continue;
                    }

                    if (lower.StartsWith("repair"))
                    {
                        matches = true;
                    }
                    else if (lower == "red_bean_store")
                    {
                        matches = objTitle.Contains("red bean store");
                    }
                    else if (lower == "world_map")
                    {
                        // 399 "Search for field missions | Open the map": prod-1962 WorldMap.lua reports the map to
                        // encounter 0 ("MAP_CLOSED") when the player closes it.
                        matches = objTitle.Contains("open the map") || objDesc.Contains("open the map");
                    }
                    else if (lower == "purchase_glider_pad")
                    {
                        matches = objTitle.Contains("purchase glider pad");
                    }
                    else if (lower == "advanced_battleframe")
                    {
                        // 497 "Complete Advanced Battlelab | Upgrade to an Advanced Battleframe".
                        matches = objTitle.Contains("advanced battlelab") || objDesc.Contains("advanced battleframe");
                    }
                    else if (lower == "salvage")
                    {
                        matches = objTitle.StartsWith("salvage");
                    }
                    else if (lower == "augment_select")
                    {
                        matches = objTitle.Contains("for augmentation");
                    }
                    else if (lower == "augment")
                    {
                        matches = objTitle.StartsWith("augment");
                    }
                    else if (lower.StartsWith("perk_"))
                    {
                        // 866 perk rows: "Slot the highlighted Perk", "Unslot the Perk", "Slot a Perk of your choice", "Lock in your Perk".
                        matches = lower switch
                        {
                            "perk_slot" => objTitle.StartsWith("slot ") && objTitle.Contains("perk"),
                            "perk_unslot" => objTitle.StartsWith("unslot") && objTitle.Contains("perk"),
                            "perk_lock" => objTitle.StartsWith("lock in") && objTitle.Contains("perk"),
                            _ => false,
                        };
                    }
                    else if (lower == "door_opened")
                    {
                        matches = objTitle.Contains("door") || objDesc.Contains("door");
                    }
                    else if (lower == "strifebringer_explosive")
                    {
                        // Only the strifebringer objective (mission 472) counts planted explosives.
                        matches = objTitle.Contains("strifebringer") || objDesc.Contains("strifebringer");
                    }
                    else if (lower.Contains("jumpjet") && (objTitle.Contains("jumpjet") || objDesc.Contains("jumpjet") || objTitle.Contains("jump") || objDesc.Contains("jump")))
                    {
                        matches = true;
                    }
                    // PIN RECONSTRUCTION FIX (BUG-0071, revised): a glider pad fires "glider"/
                    // "glider_pad" (EndInteractionCommand). Mission 471's two stages share the exact
                    // same SDB Description ("Fly Through Each Ring that Appears") and differ only in
                    // Title ("Use the Glider Pad" vs "Fly Through the Rings to the Mountain Base"),
                    // so the old title-OR-description match let a single pad touch complete both -
                    // the player never saw a ring. The pad event now only satisfies a pad objective;
                    // the ring stage is completed by GliderRingCourse, which spawns the actual rings
                    // and tracks the flight through them. Matching a pad event against a ring stage
                    // is explicitly refused here rather than merely not matched, so that the generic
                    // fallbacks below cannot quietly re-introduce the same shortcut.
                    else if (lower.Contains("glider") || lower.Contains("fly") || lower.Contains("ring"))
                    {
                        var objectiveIsRingStage = objTitle.Contains("ring") || objTitle.Contains("fly through");
                        var objectiveIsPadStage = objTitle.Contains("glider pad") || objTitle.Contains("use the glider") || objTitle.Contains("use a glider") || objTitle.Contains("glider to reach");
                        var eventIsPadTouch = lower.Contains("glider_pad") || lower == "glider";

                        if (objectiveIsRingStage)
                        {
                            matches = !eventIsPadTouch && (lower.Contains("ring") || lower.Contains("fly"));
                        }
                        else if (objectiveIsPadStage)
                        {
                            matches = true;
                        }
                        else
                        {
                            matches = objTitle.Contains("glider") || objDesc.Contains("glider");
                        }
                    }
                    else if ((lower.Contains("thumper") || lower.Contains("calldown")) &&
                             (objTitle.Contains("thumper") || objDesc.Contains("thumper") || objTitle.Contains("calldown") || objDesc.Contains("calldown") || objTitle.Contains("defend") || objDesc.Contains("defend")))
                    {
                        matches = true;
                    }
                    else if ((lower.Contains("vehicle") || lower.Contains("lgv")) &&
                             (objTitle.Contains("vehicle") || objDesc.Contains("vehicle") || objTitle.Contains("lgv") || objDesc.Contains("lgv") || objTitle.Contains("ride") || objDesc.Contains("ride") || objTitle.Contains("motor pool") || objDesc.Contains("motor pool")))
                    {
                        matches = true;
                    }
                    else if ((lower.Contains("printer") || lower.Contains("craft")) &&
                             (objTitle.Contains("printer") || objDesc.Contains("printer") || objTitle.Contains("craft") || objDesc.Contains("craft") || objTitle.Contains("fabricat") || objDesc.Contains("fabricat")))
                    {
                        matches = true;
                    }
                    else if ((lower.Contains("resupply") || lower.Contains("ammo")) &&
                             (objTitle.Contains("resupply") || objDesc.Contains("resupply") || objTitle.Contains("ammo") || objDesc.Contains("ammo")))
                    {
                        matches = true;
                    }
                    else if ((lower.Contains("server_core") || lower.Contains("sin_relay") || lower.Contains("relay_antenna")) &&
                             (objTitle.Contains("server") || objDesc.Contains("server") || objTitle.Contains("core") || objDesc.Contains("core") || objTitle.Contains("relay") || objDesc.Contains("relay") || objTitle.Contains("antenna") || objDesc.Contains("antenna") || objTitle.Contains("resynchronize") || objDesc.Contains("resynchronize") || objTitle.Contains("repair") || objDesc.Contains("repair")))
                    {
                        matches = true;
                    }
                    else if ((lower.Contains("sin") || lower.Contains("uplink") || lower.Contains("tower")) &&
                             (objTitle.Contains("sin") || objTitle.Contains("uplink") || objTitle.Contains("tower") || objTitle.Contains("interface") ||
                              objDesc.Contains("sin") || objDesc.Contains("uplink") || objDesc.Contains("tower") || objDesc.Contains("interact") || objDesc.Contains("press 'e'")))
                    {
                        matches = true;
                    }
                    else if ((lower.Contains("garage") || lower.Contains("terminal_garage") || lower.Contains("inventory") || lower.Contains("loadout") || lower.Contains("paperdoll")) &&
                             (objTitle.Contains("garage") || objTitle.Contains("unlock") || objDesc.Contains("garage") || objDesc.Contains("unlock") || objTitle.Contains("equip") || objDesc.Contains("equip") ||
                              // Round 26: 635 "Open Loadout Menu / Access the Battleframe Loadout" never matched the garage events
                              objTitle.Contains("loadout") || objDesc.Contains("loadout")))
                    {
                        matches = true;
                    }
                    else if (lower == "unlock_secondary_weapon_slot" || lower == "unlock_secondary_slot" || lower.Contains("unlock_secondary"))
                    {
                        // prod-1962 marks slot unlocking obsolete: its ScriptedTutorial
                        // calls Finish without MissionReceipt. Mission 425 uses the
                        // verified garage interaction above as a project adaptation.
                        if (objTitle.Contains("unlock") || objDesc.Contains("unlock") || objTitle.Contains("slot") || objDesc.Contains("slot"))
                        {
                            matches = true;
                        }
                    }
                    else if ((lower.Contains("equip") || lower.Contains("slot_gear") || lower.Contains("slot_visual")) &&
                             (objTitle.Contains("equip") || objTitle.Contains("secondary weapon") || objDesc.Contains("equip") || objTitle.Contains("perk") || objDesc.Contains("perk")))
                    {
                        matches = true;
                    }
                    else if (lower.Contains("terminal_arc_job_board") || lower.Contains("job_board") || lower.Contains("jobboard"))
                    {
                        if (objTitle.Contains("job board") || objDesc.Contains("job board") || objTitle.Contains("job") || objDesc.Contains("job"))
                        {
                            matches = true;
                        }
                    }
                    else if ((lower.Contains("interact") || lower.Contains("terminal")) &&
                             (objTitle.Contains("interact") || objTitle.Contains("press 'e'") || objTitle.Contains("learn how to interact") ||
                              objTitle.Contains("interface") || objTitle.Contains("terminal") || objTitle.Contains("garage") || objTitle.Contains("sin") || objTitle.Contains("uplink") ||
                              objDesc.Contains("interact") || objDesc.Contains("terminal") || objDesc.Contains("garage") || objDesc.Contains("uplink") || objDesc.Contains("press 'e'")))
                    {
                        matches = true;
                    }
                    else if (lower.Contains("terminal_interact") || lower.Contains("terminal_garage") || lower.Contains("terminal_sin") || lower.Contains("sin_uplink"))
                    {
                        var isGarageEvent = lower.Contains("garage");
                        if (objTitle.Contains("sin") || objTitle.Contains("uplink") || objTitle.Contains("tower") ||
                            objDesc.Contains("sin ") || objDesc.Contains("uplink") || objDesc.Contains("tower") ||
                            (isGarageEvent && (objTitle.Contains("garage") || objDesc.Contains("garage"))) ||
                            objTitle.Contains("interact") || objDesc.Contains("interact"))
                        {
                            matches = true;
                        }
                    }

                    if (matches)
                    {
                        Logger.Information("Player 0x{PlayerId:X16} advancing objective on UIEvent '{UiEvent}' for Mission {MissionId} Objective {ObjIdx}",
                            player.PlayerId, uiEvent, mission.MissionId, obj.ObjectiveIdx);
                        _actionBurst.Value?.Add((player.PlayerId, mission.MissionId));
                        AdvanceObjective(player, mission.MissionId, obj.ObjectiveIdx);

                        // Special handling for SIN Uplink missions (Mission 636 & Mission 469):
                        // If completing the interaction while on Order 0 (e.g. "Return to the SIN Tower"),
                        // also advance the interaction objective (Order 1) so the entire SIN Uplink mission completes
                        if ((mission.MissionId == 636 || mission.MissionId == 469) &&
                            (lower.Contains("sin_uplink") || lower.Contains("sin_tower") || lower == "interact"))
                        {
                            var remainingInteractObj = mission.Objectives.Values
                                .FirstOrDefault(o => o.Status == 1 && (o.Order == 1 || o.Title.Contains("interact", StringComparison.OrdinalIgnoreCase) || o.Title.Contains("interface", StringComparison.OrdinalIgnoreCase)));
                            if (remainingInteractObj != null)
                            {
                                Logger.Information("Player 0x{PlayerId:X16} also completing interaction objective for SIN mission {MissionId} Objective {ObjIdx}",
                                    player.PlayerId, mission.MissionId, remainingInteractObj.ObjectiveIdx);
                                AdvanceObjective(player, mission.MissionId, remainingInteractObj.ObjectiveIdx);
                            }
                        }

                        break;
                    }
                }
            }
        }
    }

    private static readonly System.Threading.AsyncLocal<HashSet<(ulong, uint)>> _actionBurst = new();

    /// <summary>
    /// Scope for the UI events raised by ONE player action (a terminal interaction raises 3-8 of them): inside it a
    /// mission advances by at most one stage. Without it, mission 472's SIN Server Core terminal completed five stages.
    /// </summary>
    public static IDisposable ActionBurst()
    {
        var previous = _actionBurst.Value;
        _actionBurst.Value = [];
        return new BurstScope(previous);
    }

    private sealed class BurstScope(HashSet<(ulong, uint)> previous) : IDisposable
    {
        public void Dispose() => _actionBurst.Value = previous;
    }

    private void UpdateMissionMapMarker(INetworkPlayer player, PlayerMissionState state)
    {
        if (player?.CharacterEntity == null || state == null)
        {
            return;
        }

        ClearMissionMapMarker(player, state);

        var activeObj = state.Objectives.Values
            .FirstOrDefault(o => o.Status == 1 && o.Order == state.CurrentStageOrder && o.WaypointId > 0);

        if (activeObj == null)
        {
            activeObj = state.Objectives.Values
                .Where(o => o.Order >= state.CurrentStageOrder && o.WaypointId > 0)
                .OrderBy(o => o.Order)
                .FirstOrDefault();
        }

        if (activeObj != null && IsNonProximityObjective(activeObj.Title, activeObj.Description))
        {
            ClearMissionMapMarker(player, state);
            return;
        }

        if (activeObj != null && activeObj.WaypointId > 0)
        {
            var waypoint = SDBInterface.GetMissionWaypoint(activeObj.WaypointId);
            if (waypoint != null)
            {
                var pos = SDBInterface.GetMissionWaypointPosition(activeObj.WaypointId, _shard?.ZoneId ?? 0);
                ushort markerType = (ushort)(waypoint.MapMarkerType != 0 ? waypoint.MapMarkerType : 3);
                var markerData = new PersonalMapMarkerData
                {
                    MarkerType = markerType,
                    TitleId = waypoint.LocalizedNameId,
                    Position = pos,
                    HasDuration = 0,
                    EncounterId = new EntityId { Backing = 0 },
                    EncounterMarkerId = new EntityId { Backing = 0 }
                };

                state.ActiveMapMarkerIndex = player.CharacterEntity.AddMapMarker(markerData);
                Logger.Information("Set 3D mission waypoint marker {MarkerIndex} at {Pos} for player 0x{PlayerId:X16}, mission {MissionId}",
                    state.ActiveMapMarkerIndex, pos, player.PlayerId, state.MissionId);
            }
        }
    }

    private void ClearMissionMapMarker(INetworkPlayer player, PlayerMissionState state)
    {
        if (player?.CharacterEntity != null && state?.ActiveMapMarkerIndex != null)
        {
            player.CharacterEntity.RemoveMapMarker(state.ActiveMapMarkerIndex.Value);
            state.ActiveMapMarkerIndex = null;
        }
    }

    public static string FormatObjectiveString(string text, uint currentCount = 0, uint targetCount = 1)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        text = text.TrimEnd('\0', ' ');

        var formatted = Regex.Replace(
            text,
            @"\{(\d+)\}\s*/\s*\{(\d+)\}",
            m =>
            {
                var effectiveTarget = targetCount > 1 ? targetCount : (uint.TryParse(m.Groups[2].Value, out var t) && t == 37527 ? 3u : 1u);
                return $"{currentCount}/{effectiveTarget}";
            });

        formatted = Regex.Replace(
            formatted,
            @"\{(\d+)\}",
            m => $"{currentCount}");

        return formatted;
    }

    public object ExportPlayerState(ulong playerId)
    {
        ClearReturnRewardReadiness(playerId);
        _pendingInstanceArrivals.TryRemove(playerId, out _);
        _checkpointPreparedPlayers.TryRemove(playerId, out _);
        _checkpointOwners.TryRemove(playerId, out _);
        _pendingReturnArrivals.TryRemove(playerId, out _);
        return _playerMissions.TryRemove(playerId, out var state) ? state : null;
    }

    public void ImportPlayerState(ulong playerId, object state)
    {
        if (state is ConcurrentDictionary<uint, PlayerMissionState> missions)
        {
            _playerMissions[playerId] = missions;
            var player = _shard.Clients.Values.FirstOrDefault(current => current.PlayerId == playerId && OwnsCheckpointPlayer(current));
            if (player != null)
            {
                _checkpointPreparedPlayers[playerId] = (player, player.CharacterEntity);
                RecordCheckpointOwner(player);
            }
        }
    }

    private void OnPlayerDisconnected(INetworkPlayer player)
    {
        if (player?.CharacterEntity != null && ReferenceEquals(player.AssignedShard, _shard) &&
            ReferenceEquals(player.CharacterEntity.Shard, _shard) && ReferenceEquals(_shard.Missions, this) &&
            !_shard.Clients.Values.Any(current => current.PlayerId == player.PlayerId && !ReferenceEquals(current, player)))
        {
            ClearCheckpointLifetime(player, player.CharacterEntity);
            // ExportPlayerState removes memory before the transfer disconnect; do not replace
            // the previously saved progress with an empty snapshot while the next shard adopts it.
            if (_checkpointOwners.TryGetValue(player.PlayerId, out var owner) && ReferenceEquals(owner.Player, player) &&
                ReferenceEquals(owner.Character, player.CharacterEntity) &&
                _playerMissions.TryGetValue(player.PlayerId, out var missions) && ReferenceEquals(owner.Missions, missions) &&
                _checkpointOwners.TryRemove(new KeyValuePair<ulong, (INetworkPlayer Player, CharacterEntity Character, ConcurrentDictionary<uint, PlayerMissionState> Missions)>(player.PlayerId, owner)))
            {
                PersistMissionCheckpoints(player, recordOwner: false);
                _playerMissions.TryRemove(new KeyValuePair<ulong, ConcurrentDictionary<uint, PlayerMissionState>>(player.PlayerId, missions));
            }
        }
    }

    public void Tick(double deltaTime, ulong currentTime, System.Threading.CancellationToken ct)
    {
        // Process time-gated components for this service
        TickDirectedTimers();
        TickInstanceTransports();
        TickSequences();
        TickSpawnSettles();
        TickOnlineMinutes(currentTime);

        // Defend objectives must progress while the player stands still (movement-driven checks never fire then).
        if (currentTime - _lastDefendTick >= 1000)
        {
            _lastDefendTick = currentTime;
            foreach (var client in _shard.Clients.Values)
            {
                if (client is { } np && _playerMissions.TryGetValue(np.PlayerId, out var playerMissions))
                {
                    EvaluateDefendObjectives(np, playerMissions);
                    EvaluateHubArrivalRows(np, playerMissions);
                    EvaluateLoadoutTutorial(np, playerMissions, currentTime);

                    // Round 26: "reach" steps are also checked for a player standing still (movement-driven
                    // checks never fire then, e.g. when the anchor is where the previous step left the player).
                    if (np.CharacterEntity is { } body)
                    {
                        foreach (var mission in playerMissions.Values.Where(m => m.Status == 2 &&
                                     GetDirectedStep(m.MissionId, m.CurrentStageOrder) is { Kind: DirectedStepKind.Reach }).ToList())
                        {
                            CheckDirectedReach(np, body.Position, mission);
                        }
                    }
                }
            }
        }
    }

    private ulong _lastDefendTick;

    // Waypoint-less "Return To Copacabana" rows (867) have nothing for proximity to test; they complete when
    // the player is inside the Copacabana hub (New Eden 448). Hub center = the Copacabana landing.
    private static readonly System.Numerics.Vector3 CopacabanaHubCenter = new(-380f, -428f, 428.5f);
    private const float CopacabanaHubRadius = 150f;

    private void EvaluateHubArrivalRows(INetworkPlayer player, System.Collections.Concurrent.ConcurrentDictionary<uint, PlayerMissionState> missions)
    {
        if (_shard.ZoneId != 448 || player.CharacterEntity == null ||
            System.Numerics.Vector2.Distance(new(player.CharacterEntity.Position.X, player.CharacterEntity.Position.Y),
                new(CopacabanaHubCenter.X, CopacabanaHubCenter.Y)) > CopacabanaHubRadius)
        {
            return;
        }

        foreach (var mission in missions.Values.Where(m => m.Status == 2).ToList())
        {
            var row = mission.Objectives.Values.FirstOrDefault(r => r.Status == 1 && r.Order == mission.CurrentStageOrder &&
                r.WaypointId == 0 && r.Title.TrimEnd('\0').Equals("Return To Copacabana", StringComparison.OrdinalIgnoreCase));
            if (row != null)
            {
                CompleteObjective(player, mission.MissionId, row.ObjectiveIdx);
            }
        }
    }
}

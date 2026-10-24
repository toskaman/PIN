using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Generic;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.Missions;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public class MissionServiceTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly MissionService _service;
    private readonly MissionAndMarkerController _controller;

    public MissionServiceTests()
    {
        _shard = new FakeShard();
        _player = new TestPlayer(_shard)
        {
            PlayerId = 1001
        };
        var character = new CharacterEntity(_shard, 1001);
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, character);

        _controller = new MissionAndMarkerController();
        _controller.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());

        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        _shard.Clients[(uint)_player.PlayerId] = _player;
    }

    public void Dispose()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>());
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    [Fact]
    public void ActivateMission_WhenValidMission_SendsAckStatusAndObjectives()
    {
        var mission = new Mission { Id = 501, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 501, Order = 1, Name = "Kill 5 Aranhas" },
            new() { MissionId = 501, Order = 2, Name = "Return to Accord Officer" }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [501] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [501] = objectives });

        bool result = _service.ActivateMission(_player, 501);

        Assert.True(result);
        var activeMissions = _service.GetPlayerMissions(_player.PlayerId);
        Assert.Single(activeMissions);
        Assert.Equal(501u, activeMissions.First().MissionId);
        Assert.Equal((byte)2, activeMissions.First().Status);

        // Packets: MissionActivationAck, MissionStatusChanged, 2x MissionObjectiveUpdated = 4 packets
        Assert.Equal(4, _player.SequencedMessages.Count);

        var ack = new MissionActivationAck();
        ack.Unpack(_player.SequencedMessages.ElementAt(0).Span[13..]);
        Assert.Equal(501u, ack.MissionId);
        Assert.Equal((byte)1, ack.Success);

        var status = new MissionStatusChanged();
        status.Unpack(_player.SequencedMessages.ElementAt(1).Span[13..]);
        Assert.Equal(501ul, status.MissionId);
        Assert.Equal((byte)2, status.Status);

        var obj1 = new MissionObjectiveUpdated();
        obj1.Unpack(_player.SequencedMessages.ElementAt(2).Span[13..]);
        Assert.Equal(501ul, obj1.MissionId);
        Assert.Equal(0u, obj1.ObjectiveIdx); // 0-based wire index (client RE 0xced79a)
        Assert.Equal("Kill 5 Aranhas", obj1.TextObjectiveTitle);

        var obj2 = new MissionObjectiveUpdated();
        obj2.Unpack(_player.SequencedMessages.ElementAt(3).Span[13..]);
        Assert.Equal(501ul, obj2.MissionId);
        Assert.Equal(1u, obj2.ObjectiveIdx);
        Assert.Equal("Return to Accord Officer", obj2.TextObjectiveTitle);
    }

    [Fact]
    public void ActivateMission_WhenInvalidMission_SendsFailureAck()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());

        bool result = _service.ActivateMission(_player, 9999);

        Assert.False(result);
        Assert.Single(_player.SequencedMessages);

        var ack = new MissionActivationAck();
        ack.Unpack(_player.SequencedMessages.First().Span[13..]);
        Assert.Equal(9999u, ack.MissionId);
        Assert.Equal((byte)0, ack.Success);
    }

    [Fact]
    public void UpdateObjectiveProgress_UpdatesAndSendsObjectiveUpdated()
    {
        var mission = new Mission { Id = 501, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 501, Order = 1, Name = "Kill Aranhas" }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [501] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [501] = objectives });

        _service.ActivateMission(_player, 501);
        _player.SequencedMessages.Clear();

        bool updated = _service.UpdateObjectiveProgress(_player, 501, 1, 3, 5);
        Assert.True(updated);

        var state = _service.GetPlayerMission(_player.PlayerId, 501);
        var obj = state.Objectives[1];
        Assert.Equal(3u, obj.CurrentCount);
        Assert.Equal(5u, obj.TargetCount);
        Assert.Equal("3/5", obj.ProgressText);
        Assert.Equal(0.6f, obj.Percentage, 0.01f);
        Assert.Equal((byte)1, obj.Status);

        Assert.Single(_player.SequencedMessages);
        var msg = new MissionObjectiveUpdated();
        msg.Unpack(_player.SequencedMessages.First().Span[13..]);
        Assert.Equal(501ul, msg.MissionId);
        Assert.Equal(0u, msg.ObjectiveIdx); // 0-based wire index
        Assert.Equal("3/5", msg.TextObjectiveProgress);
        Assert.Equal(0.6f, msg.Unk3, 0.01f);
        Assert.Equal((byte)1, msg.Status);
    }

    [Fact]
    public void UpdateObjectiveProgress_WhenAllCompleted_CompletesMissionAndDistributesRewards()
    {
        var mission = new Mission { Id = 501, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 501, Order = 1, Name = "Kill Aranhas" }
        };
        var rewards = new List<MissionRewards>
        {
            new() { MissionId = 501, ItemId = 101, Quantity = 50 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [501] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [501] = objectives });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [501] = rewards });

        _service.ActivateMission(_player, 501);
        _player.SequencedMessages.Clear();

        _service.UpdateObjectiveProgress(_player, 501, 1, 5, 5);

        var state = _service.GetPlayerMission(_player.PlayerId, 501);
        Assert.Equal((byte)3, state.Status);

        // Packets: MissionObjectiveUpdated (completed), MissionStatusChanged (3 = completed), plus reward packets
        Assert.True(_player.SequencedMessages.Count >= 2);

        var statusMsg = new MissionStatusChanged();
        statusMsg.Unpack(_player.SequencedMessages.ElementAt(1).Span[13..]);
        Assert.Equal(501ul, statusMsg.MissionId);
        Assert.Equal((byte)3, statusMsg.Status);
    }

    [Fact]
    public void AdvanceObjective_IncrementsCount()
    {
        var mission = new Mission { Id = 501, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 501, Order = 1, Name = "Kill Aranhas" }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [501] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [501] = objectives });

        _service.ActivateMission(_player, 501);
        _service.UpdateObjectiveProgress(_player, 501, 1, 0, 3);

        _service.AdvanceObjective(_player, 501, 1, 2);

        var state = _service.GetPlayerMission(_player.PlayerId, 501);
        Assert.Equal(2u, state.Objectives[1].CurrentCount);
        Assert.Equal("2/3", state.Objectives[1].ProgressText);
    }

    [Fact]
    public void AbortMission_SendsStatus0AndRemovesMission()
    {
        var mission = new Mission { Id = 501, IsAchievement = 0 };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [501] = mission });

        _service.ActivateMission(_player, 501);
        _player.SequencedMessages.Clear();

        bool aborted = _service.AbortMission(_player, 501);

        Assert.True(aborted);
        Assert.Null(_service.GetPlayerMission(_player.PlayerId, 501));

        Assert.Single(_player.SequencedMessages);
        var msg = new MissionStatusChanged();
        msg.Unpack(_player.SequencedMessages.First().Span[13..]);
        Assert.Equal(501ul, msg.MissionId);
        Assert.Equal((byte)0, msg.Status);
    }

    [Fact]
    public void HandleRequestMissionAvailability_SendsAvailableMissions()
    {
        var missions = new Dictionary<uint, Mission>
        {
            [101] = new() { Id = 101, IsAchievement = 0 },
            [102] = new() { Id = 102, IsAchievement = 0 },
            [999] = new() { Id = 999, IsAchievement = 1 } // Achievement, should be filtered out
        };
        SDBInterface.SetMissionsForTesting(missions);

        _service.HandleRequestMissionAvailability(_player, 0, 0);

        Assert.Single(_player.SequencedMessages);
        var msg = new MissionsAvailable();
        msg.Unpack(_player.SequencedMessages.First().Span[13..]);
        Assert.Equal(2, msg.Missions.Length);
        Assert.Contains(msg.Missions, m => m.MissionId == 101 && m.MissionAvailability == 1);
        Assert.Contains(msg.Missions, m => m.MissionId == 102 && m.MissionAvailability == 1);
    }

    [Fact]
    public void ActivateMissionCommand_ExtractsIdFromCommentAndActivatesMission()
    {
        var mission = new Mission { Id = 30698, IsAchievement = 0 };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [30698] = mission });

        var def = new ActivateMissionCommandDef
        {
            Id = 105951,
            Comment = "30698. Activate Mission Test ; Test the Activate Mission Command"
        };
        var cmd = new ActivateMissionCommand(def);

        var charEntity = new CharacterEntity(_shard, 1001) { Player = _player };
        var context = new Context(_shard, charEntity);
        var result = new CommandResult();

        cmd.Execute(context, ref result);

        var active = _service.GetPlayerMission(_player.PlayerId, 30698);
        Assert.NotNull(active);
        Assert.Equal((byte)2, active.Status);
    }

    [Fact]
    public void CharacterDiedEvent_AdvancesActiveMissionObjective()
    {
        var mission = new Mission { Id = 501, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 501, Order = 1, Name = "Kill Bugs" }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [501] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [501] = objectives });

        _service.ActivateMission(_player, 501);
        _service.UpdateObjectiveProgress(_player, 501, 1, 0, 5);

        var npc = new CharacterEntity(_shard, 2001)
        {
            TypeId = 42
        };

        _shard.EventBus.Publish(new CharacterDiedEvent(npc));

        var state = _service.GetPlayerMission(_player.PlayerId, 501);
        Assert.Equal(1u, state.Objectives[1].CurrentCount);
    }

    [Fact]
    public void CompleteMission_DistributesLootAndSendsDisplayRewards()
    {
        var charEntity = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = charEntity;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, charEntity);

        var mission = new Mission { Id = 777, Points = 2500, LocalizedNameId = 11861, IsAchievement = 0 };
        var rewards = new List<MissionRewards>
        {
            new() { MissionId = 777, ItemId = 10, Quantity = 50 } // Crystite
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [777] = mission });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [777] = rewards });

        _service.ActivateMission(_player, 777);
        _player.SentPackets.Clear();

        uint initialCrystite = _player.Inventory.GetResourceQuantity(10);
        uint initialXp = charEntity.ProgressionXp;

        bool completed = _service.CompleteMission(_player, 777);

        Assert.True(completed);
        Assert.Equal(3, _service.GetPlayerMission(_player.PlayerId, 777)!.Status);
        Assert.Equal(initialXp + 2500, charEntity.ProgressionXp);
        Assert.Equal(initialCrystite + 50, _player.Inventory.GetResourceQuantity(10));
    }

    [Fact]
    public void ActivateMission_InitializesDagStages_OnlyFirstStageIsActive()
    {
        var mission = new Mission { Id = 99801, IsAchievement = 0, Points = 3000 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 99801, Order = 1, Name = "Stage 1A: Gather Spore Samples", WaypointId = 101, HasUiPopup = 0 },
            new() { MissionId = 99801, Order = 1, Name = "Stage 1B: Clear Toxic Vents", WaypointId = 102, HasUiPopup = 0 },
            new() { MissionId = 99801, Order = 2, Name = "Stage 2: Deliver Samples to Accord Lab", WaypointId = 103, HasUiPopup = 1 },
            new() { MissionId = 99801, Order = 3, Name = "Stage 3: Defend Lab against Chosen Strike", WaypointId = 104, HasUiPopup = 1 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [99801] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [99801] = objectives });

        bool activated = _service.ActivateMission(_player, 99801);
        Assert.True(activated);

        var state = _service.GetPlayerMission(_player.PlayerId, 99801);
        Assert.NotNull(state);
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal(3u, state.MaxStageOrder);
        Assert.Equal(4, state.Objectives.Count);

        // Stage 1 objectives must be Status 1 (Active)
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal((byte)1, state.Objectives[2].Status);

        // Stage 2 and 3 objectives must be Status 0 (Pending/Locked)
        Assert.Equal((byte)0, state.Objectives[3].Status);
        Assert.Equal((byte)0, state.Objectives[4].Status);
    }

    [Fact]
    public void DagProgression_PartialStageCompletion_DoesNotAdvanceStage()
    {
        var mission = new Mission { Id = 99802, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 99802, Order = 1, Name = "Kill 3 Bandits", WaypointId = 201 },
            new() { MissionId = 99802, Order = 1, Name = "Retrieve Stolen Tech", WaypointId = 202 },
            new() { MissionId = 99802, Order = 2, Name = "Report Back", WaypointId = 203 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [99802] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [99802] = objectives });

        _service.ActivateMission(_player, 99802);
        _player.SequencedMessages.Clear();

        // Complete only objective 1
        _service.UpdateObjectiveProgress(_player, 99802, 1, 3, 3);

        var state = _service.GetPlayerMission(_player.PlayerId, 99802);
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal((byte)2, state.Objectives[1].Status); // Completed
        Assert.Equal((byte)1, state.Objectives[2].Status); // Still Active
        Assert.Equal((byte)0, state.Objectives[3].Status); // Still Pending
    }

    [Fact]
    public void DagProgression_AllStageObjectivesCompleted_UnlocksNextStage()
    {
        var mission = new Mission { Id = 99803, IsAchievement = 0, Points = 2000 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 99803, Order = 1, Name = "Infiltrate Base", WaypointId = 301 },
            new() { MissionId = 99803, Order = 1, Name = "Hack Security Terminal", WaypointId = 302 },
            new() { MissionId = 99803, Order = 2, Name = "Extract the Data Core", WaypointId = 303, HasUiPopup = 1 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [99803] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [99803] = objectives });

        _service.ActivateMission(_player, 99803);
        _player.SequencedMessages.Clear();

        // Complete both stage 1 objectives
        _service.UpdateObjectiveProgress(_player, 99803, 1, 1, 1);
        _service.UpdateObjectiveProgress(_player, 99803, 2, 1, 1);

        var state = _service.GetPlayerMission(_player.PlayerId, 99803);
        Assert.Equal(2u, state.CurrentStageOrder);
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Equal((byte)2, state.Objectives[2].Status);
        Assert.Equal((byte)1, state.Objectives[3].Status); // Now UNLOCKED and Active!

        // Verify notification sent for Stage 2 objective update
        var updatedObj = _player.SequencedMessages
            .Select(m =>
            {
                try
                {
                    var msg = new MissionObjectiveUpdated();
                    msg.Unpack(m.Span[13..]);
                    return msg;
                }
                catch
                {
                    return null;
                }
            })
            .Where(m => m != null && m.ObjectiveIdx == 2) // wire index is 0-based (third objective)
            .LastOrDefault();

        Assert.NotNull(updatedObj);
        Assert.Equal((byte)1, updatedObj.Status);
        Assert.Equal("Extract the Data Core", updatedObj.TextObjectiveTitle);
    }

    [Fact]
    public void DagProgression_FinalStageCompleted_CompletesMissionAndDispatchesRewards()
    {
        var mission = new Mission { Id = 99804, IsAchievement = 0, Points = 2000, LocalizedNameId = 11861 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 99804, Order = 1, Name = "Stage 1", WaypointId = 401 },
            new() { MissionId = 99804, Order = 2, Name = "Stage 2", WaypointId = 402 }
        };
        var rewards = new List<MissionRewards>
        {
            new() { MissionId = 99804, ItemId = 10, Quantity = 250 } // 250 Crystite
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [99804] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [99804] = objectives });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [99804] = rewards });

        _service.ActivateMission(_player, 99804);
        var initialXp = _player.CharacterEntity.ProgressionXp;
        var initialCrystite = _player.Inventory.GetResourceQuantity(10);

        // Complete Stage 1
        _service.UpdateObjectiveProgress(_player, 99804, 1, 1, 1);

        // Complete Stage 2 (final)
        _service.UpdateObjectiveProgress(_player, 99804, 2, 1, 1);

        var state = _service.GetPlayerMission(_player.PlayerId, 99804);
        Assert.Equal((byte)3, state.Status); // Completed!
        Assert.Equal(initialXp + 2000, _player.CharacterEntity.ProgressionXp);
        Assert.Equal(initialCrystite + 250, _player.Inventory.GetResourceQuantity(10));
    }

    [Fact]
    public void InitializePlayerMissions_WhenTutorialNotCompleted_StartsFirstTutorialMission()
    {
        var mission469 = new Mission { Id = 469, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 469, Order = 0, Name = "Head towards the SIN tower", WaypointId = 181 }
        };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [469] = mission469 });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [469] = objectives });

        _player.CharacterEntity.TutorialCompleted = false;
        _player.CharacterEntity.ActiveMissionId = 0;
        _player.CharacterEntity.CompletedMissions.Clear();

        _service.InitializePlayerMissions(_player);

        var state = _service.GetPlayerMission(_player.PlayerId, 469);
        Assert.NotNull(state);
        Assert.Equal((byte)2, state.Status); // Active / Engaged
        Assert.Equal(469u, _player.CharacterEntity.ActiveMissionId);
    }

    [Fact]
    public void TutorialChain_WhenCompleting469_AdvancesTo425()
    {
        var m469 = new Mission { Id = 469, IsAchievement = 0, Points = 500 };
        var m425 = new Mission { Id = 425, IsAchievement = 0, Points = 500 };
        var obj469 = new List<MissionObjective>
        {
            new() { MissionId = 469, Order = 0, Name = "Head towards SIN tower", WaypointId = 181 }
        };
        var obj425 = new List<MissionObjective>
        {
            new() { MissionId = 425, Order = 0, Name = "Proceed to Garage", WaypointId = 359 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [469] = m469, [425] = m425 });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [469] = obj469, [425] = obj425 });

        _player.CharacterEntity.TutorialCompleted = false;
        _player.CharacterEntity.ActiveMissionId = 0;
        _player.CharacterEntity.CompletedMissions.Clear();

        _service.ActivateMission(_player, 469);
        _service.CompleteMission(_player, 469);

        // 469 is completed and recorded
        Assert.Contains(469u, _player.CharacterEntity.CompletedMissions);

        // 425 is automatically activated
        var state425 = _service.GetPlayerMission(_player.PlayerId, 425);
        Assert.NotNull(state425);
        Assert.Equal((byte)2, state425.Status);
        Assert.Equal(425u, _player.CharacterEntity.ActiveMissionId);
    }

    [Fact]
    public void FindNextAvailableMission_WhenTutorialDone_FindsGoldenPathMission()
    {
        _player.CharacterEntity.TutorialCompleted = true;
        _player.CharacterEntity.CurrentLevel = 10;
        _player.CharacterEntity.CompletedMissions.Clear();

        var goldenPaths = new Dictionary<uint, List<GoldenPath>>
        {
            [124] =
            [
                new() { MissionchainId = 124, MissionId = 815, LevelReq = 9, Order = 0 },
                new() { MissionchainId = 124, MissionId = 867, LevelReq = 9, Order = 1 }
            ]
        };

        var missions = new Dictionary<uint, Mission>
        {
            [815] = new() { Id = 815, IsAchievement = 0 },
            [867] = new() { Id = 867, IsAchievement = 0 }
        };

        SDBInterface.SetGoldenPathForTesting(goldenPaths);
        SDBInterface.SetMissionsForTesting(missions);

        var next = _service.FindNextAvailableMission(_player);
        Assert.Equal(815u, next);

        // Mark 815 completed, should advance to 867
        _player.CharacterEntity.CompletedMissions.Add(815);
        var nextAfter815 = _service.FindNextAvailableMission(_player);
        Assert.Equal(867u, nextAfter815);
    }

    [Fact]
    public void HandleRequestMissionAvailability_FiltersCompletedAndActive_AndCapsAtSafeBatch()
    {
        var missions = new Dictionary<uint, Mission>();
        for (uint i = 1; i <= 20; i++)
        {
            missions[i] = new Mission { Id = i, IsAchievement = 0 };
        }
        missions[99] = new Mission { Id = 99, IsAchievement = 1 }; // Achievement

        SDBInterface.SetMissionsForTesting(missions);

        _player.CharacterEntity.CompletedMissions.Add(1); // Already completed
        _player.CharacterEntity.CompletedMissions.Add(2); // Already completed
        _player.CharacterEntity.ActiveMissionId = 3;       // Currently active

        _service.HandleRequestMissionAvailability(_player, 0, 0);

        Assert.Single(_player.SequencedMessages);
        var msg = new MissionsAvailable();
        msg.Unpack(_player.SequencedMessages.First().Span[13..]);

        // MaxJobBoardMissions is 6
        Assert.Equal(6, msg.Missions.Length);
        Assert.DoesNotContain(msg.Missions, m => m.MissionId == 1);
        Assert.DoesNotContain(msg.Missions, m => m.MissionId == 2);
        Assert.DoesNotContain(msg.Missions, m => m.MissionId == 3);
        Assert.DoesNotContain(msg.Missions, m => m.MissionId == 99);
        Assert.Contains(msg.Missions, m => m.MissionId == 4);
    }

    [Fact]
    public void CheckWaypointProximity_EvaluatesAllActiveObjectivesInCurrentStage()
    {
        var mission = new Mission { Id = 888, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 888, Order = 1, Name = "Point A", WaypointId = 101 },
            new() { MissionId = 888, Order = 1, Name = "Point B", WaypointId = 102 }
        };

        var waypoints = new Dictionary<uint, MissionWaypoint>
        {
            [101] = new() { Id = 101, Location = new FauFau.Util.CommmonDataTypes.Vector3 { x = 0, y = 0, z = 0 } },
            [102] = new() { Id = 102, Location = new FauFau.Util.CommmonDataTypes.Vector3 { x = 100, y = 100, z = 0 } }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [888] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [888] = objectives });
        SDBInterface.SetMissionWaypointsForTesting(waypoints);

        _service.ActivateMission(_player, 888);

        // Player walks near Point B (100, 100, 0)
        _service.CheckWaypointProximity(_player, new System.Numerics.Vector3(105, 100, 0));

        var state = _service.GetPlayerMission(_player.PlayerId, 888);
        Assert.NotNull(state);
        // Objective 2 (Point B) reached and completed!
        Assert.Equal((byte)2, state.Objectives[2].Status);
        // Objective 1 (Point A) still active
        Assert.Equal((byte)1, state.Objectives[1].Status);
    }

    [Fact]
    public void MissionServerCommand_Next_And_Complete_And_Advance()
    {
        var mission = new Mission { Id = 7001, IsAchievement = 0, Category = 12, Frequency = 1 }; // Round 8: bounties (category 0) are not auto-pushed
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 7001, Order = 1, Name = "Test Objective", WaypointId = 0 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [7001] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [7001] = objectives });

        _player.CharacterEntity.TutorialCompleted = true;
        _player.CharacterEntity.ActiveMissionId = 0;
        _player.CharacterEntity.CompletedMissions.Clear();

        var cmd = new GameServer.Systems.Admin.Commands.MissionServerCommand();
        var context = new GameServer.Systems.Admin.ServerCommandContext { Shard = _shard, SourcePlayer = _player };

        // Test /mission next
        cmd.Execute(["next"], context);
        Assert.Equal(7001u, _player.CharacterEntity.ActiveMissionId);

        // Test /mission advance
        cmd.Execute(["advance"], context);
        var state = _service.GetPlayerMission(_player.PlayerId, 7001);
        Assert.Equal(1u, state.Objectives[1].CurrentCount);

        // Test /mission complete
        cmd.Execute(["complete"], context);
        Assert.Contains(7001u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void CheckWaypointProximity_AutoAdvancesPrerequisiteUnwaypointedStage_WhenPlayerReachesNextStageWaypoint()
    {
        var mission = new Mission { Id = 990, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 990, Order = 0, Name = "Jumpjet Introduction", Description = "Learn jumpjet movement", WaypointId = 0 },
            new() { MissionId = 990, Order = 1, Name = "Travel to Waypoint 1", Description = "Move to checkpoint", WaypointId = 201 }
        };

        var waypoints = new Dictionary<uint, MissionWaypoint>
        {
            [201] = new() { Id = 201, Location = new FauFau.Util.CommmonDataTypes.Vector3 { x = 50, y = 50, z = 10 } }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [990] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [990] = objectives });
        SDBInterface.SetMissionWaypointsForTesting(waypoints);

        _service.ActivateMission(_player, 990);
        var state = _service.GetPlayerMission(_player.PlayerId, 990);
        Assert.NotNull(state);
        Assert.Equal(0u, state.CurrentStageOrder);

        // Player moves directly into proximity of Waypoint 201 (Stage 1)
        _service.CheckWaypointProximity(_player, new System.Numerics.Vector3(52, 50, 12));

        // Both Stage 0 (prerequisite) and Stage 1 objective are now completed!
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Equal((byte)2, state.Objectives[2].Status);
        Assert.Equal(1u, state.Objectives[1].CurrentCount);
        Assert.Equal(1u, state.Objectives[2].CurrentCount);
    }

    [Fact]
    public void CheckWaypointProximity_CylindricalVolume_AllowsVerticalElevationDifference()
    {
        var mission = new Mission { Id = 991, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 991, Order = 1, Name = "Climb Watchtower", Description = "Reach high platform", WaypointId = 202 }
        };

        var waypoints = new Dictionary<uint, MissionWaypoint>
        {
            [202] = new() { Id = 202, Location = new FauFau.Util.CommmonDataTypes.Vector3 { x = 100, y = 100, z = 50 } }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [991] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [991] = objectives });
        SDBInterface.SetMissionWaypointsForTesting(waypoints);

        _service.ActivateMission(_player, 991);
        var state = _service.GetPlayerMission(_player.PlayerId, 991);

        // Player is at x=120, y=100 (horizontal dist 20m <= 50m), but z=75 (vertical diff 25m <= 35m)
        _service.CheckWaypointProximity(_player, new System.Numerics.Vector3(120, 100, 75));

        Assert.Equal((byte)2, state.Objectives[1].Status);
    }

    [Fact]
    public void ActivateMission_SetsDescription_AndSINTrail_ForWaypointObjectives()
    {
        var mission = new Mission { Id = 992, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 992, Order = 1, Name = "Sprint to Tower", Description = "Use sprint and jetpack to reach tower", WaypointId = 203, ShowSINTrail = 0 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [992] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [992] = objectives });

        _service.ActivateMission(_player, 992);
        var state = _service.GetPlayerMission(_player.PlayerId, 992);
        Assert.NotNull(state);

        var obj = state.Objectives[1];
        Assert.Equal("Use sprint and jetpack to reach tower", obj.ProgressText);
        Assert.Equal((byte)1, obj.ShowSINTrail);
    }

    [Fact]
    public void CheckWaypointProximity_DoesNotSkipNonMovementObjectivesSharingSameWaypoint()
    {
        var mission = new Mission { Id = 425, IsAchievement = 0 };
        var objectives = new List<MissionObjective>
        {
            new() { MissionId = 425, Order = 0, Name = "Proceed to the Battleframe Garage", Description = "Proceed to the Battleframe Garage", WaypointId = 359 },
            new() { MissionId = 425, Order = 1, Name = "Unlock Secondary Weapon Slot", Description = "Unlock your secondary weapon slot in the Garage.", WaypointId = 359 },
            new() { MissionId = 425, Order = 2, Name = "Equip Your New Secondary Weapon", Description = "Equip the new secondary weapon you purchased.", WaypointId = 359 }
        };

        var waypoints = new Dictionary<uint, MissionWaypoint>
        {
            [359] = new() { Id = 359, Location = new FauFau.Util.CommmonDataTypes.Vector3 { x = -426, y = -378, z = 439 } }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [425] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [425] = objectives });
        SDBInterface.SetMissionWaypointsForTesting(waypoints);

        _service.ActivateMission(_player, 425);
        var state = _service.GetPlayerMission(_player.PlayerId, 425);
        Assert.NotNull(state);
        Assert.Equal(0u, state.CurrentStageOrder);

        // Player walks to Battleframe Garage (Waypoint 359)
        _service.CheckWaypointProximity(_player, new System.Numerics.Vector3(-426, -378, 439));

        // Order 0 ("Proceed to the Battleframe Garage") completes!
        Assert.Equal((byte)2, state.Objectives[1].Status);
        // Stage advances to 1
        Assert.Equal(1u, state.CurrentStageOrder);
        // Order 1 ("Unlock Secondary Weapon Slot") is active
        Assert.Equal((byte)1, state.Objectives[2].Status);
        // Order 2 ("Equip Your New Secondary Weapon") is NOT active yet (still 0)
        Assert.Equal((byte)0, state.Objectives[3].Status);

        // Another tick/proximity check at the exact same location inside the garage:
        // Must NOT complete Order 1, because "Unlock Secondary Weapon Slot" is an action objective, NOT a movement objective!
        _service.CheckWaypointProximity(_player, new System.Numerics.Vector3(-426, -378, 439));

        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal((byte)1, state.Objectives[2].Status);
        Assert.Equal((byte)0, state.Objectives[3].Status);
    }

    [Theory]
    [InlineData(469u, "interact")]
    [InlineData(469u, "terminal_interact")]
    [InlineData(469u, "terminal_garage")]
    [InlineData(636u, "interact")]
    [InlineData(636u, "terminal_interact")]
    public void SinUplinkObjective_RejectsUnrelatedTerminalEvents(uint missionId, string uiEvent)
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>
        {
            [missionId] = new() { Id = missionId, IsAchievement = 0 }
        });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [missionId] = [new() { MissionId = missionId, Order = 1, WaypointId = 181,
                Name = "Interface with the SIN tower",
                Description = "Press 'E' to interact with the Copacabana SIN Uplink" }]
        });
        Assert.True(_service.ActivateMission(_player, missionId));
        var state = _service.GetPlayerMission(_player.PlayerId, missionId);
        state.ActivatedAtMs = 0;
        var initialXp = _player.CharacterEntity.ProgressionXp;
        _service.HandleClientUIEvent(_player, uiEvent);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.DoesNotContain(missionId, _player.CharacterEntity.CompletedMissions);
        Assert.Equal(initialXp, _player.CharacterEntity.ProgressionXp);
        _service.HandleClientUIEvent(_player, "sin_uplink");
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Contains(missionId, _player.CharacterEntity.CompletedMissions);
    }

    [Theory]
    [InlineData("inventory")]
    [InlineData("paperdoll")]
    [InlineData("loadout")]
    [InlineData("garage")]
    [InlineData("terminal_garage")]
    public void OpeningEquipmentUi_DoesNotCompleteEquipObjective(string uiEvent)
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>
        {
            [425] = new() { Id = 425, IsAchievement = 0 }
        });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [425] = [new() { MissionId = 425, Order = 2,
                Name = "Equip Your New Secondary Weapon",
                Description = "Equip the new secondary weapon you purchased." }]
        });
        Assert.True(_service.ActivateMission(_player, 425));
        var state = _service.GetPlayerMission(_player.PlayerId, 425);
        state.ActivatedAtMs = 0; // Exercise matching independently of activation grace.
        var initialXp = _player.CharacterEntity.ProgressionXp;
        var initialCrystite = _player.Inventory.GetResourceQuantity(10);

        _service.HandleClientUIEvent(_player, uiEvent);

        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.DoesNotContain(425u, _player.CharacterEntity.CompletedMissions);
        Assert.Equal(initialXp, _player.CharacterEntity.ProgressionXp);
        Assert.Equal(initialCrystite, _player.Inventory.GetResourceQuantity(10));

        EquipSecondaryForTutorial();
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Contains(425u, _player.CharacterEntity.CompletedMissions);
    }

    [Theory]
    [InlineData(0u, "interact")]
    [InlineData(1u, "interact")]
    [InlineData(0u, "sin_uplink")]
    [InlineData(1u, "sin_uplink")]
    [InlineData(0u, "terminal_interact")]
    [InlineData(1u, "terminal_interact")]
    [InlineData(0u, "terminal_printer")]
    [InlineData(1u, "terminal_printer")]
    [InlineData(0u, "inventory")]
    [InlineData(1u, "inventory")]
    public void GarageTutorial_RejectsWrongInteractionTarget(uint order, string uiEvent)
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [425] = new() { Id = 425 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [425] = [new() { MissionId = 425, Order = order, WaypointId = 359,
                Name = order == 0 ? "Proceed to the Battleframe Garage" : "Unlock Secondary Weapon Slot",
                Description = "Interact with the Garage." }]
        });
        Assert.True(_service.ActivateMission(_player, 425));
        var state = _service.GetPlayerMission(_player.PlayerId, 425);
        state.ActivatedAtMs = 0;
        var xp = _player.CharacterEntity.ProgressionXp;
        _service.HandleClientUIEvent(_player, uiEvent);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal(xp, _player.CharacterEntity.ProgressionXp);
        Assert.DoesNotContain(425u, _player.CharacterEntity.CompletedMissions);
    }

    [Theory]
    [InlineData("equip_item")]
    [InlineData("slot_gear")]
    [InlineData("equip_secondary_weapon")]
    public void GarageTutorial_GenericEquipmentEventIsNotProofOfSecondaryEquipment(string uiEvent)
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [425] = new() { Id = 425 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [425] = [new() { MissionId = 425, Order = 2, Name = "Equip Your New Secondary Weapon" }]
        });
        Assert.True(_service.ActivateMission(_player, 425));
        var state = _service.GetPlayerMission(_player.PlayerId, 425);
        _service.HandleClientUIEvent(_player, uiEvent);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.DoesNotContain(425u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void HandleClientUIEvent_AdvancesSinUplinkAndGarageAndEquipObjectives()
    {
        // 1. Mission 425: Garage and Equip progression
        var mission425 = new Mission { Id = 425, IsAchievement = 0 };
        var objs425 = new List<MissionObjective>
        {
            new() { MissionId = 425, Order = 0, Name = "Proceed to the Battleframe Garage", Description = "Proceed to the Battleframe Garage", WaypointId = 359 },
            new() { MissionId = 425, Order = 1, Name = "Unlock Secondary Weapon Slot", Description = "Unlock your secondary weapon slot in the Garage.", WaypointId = 359 },
            new() { MissionId = 425, Order = 2, Name = "Equip Your New Secondary Weapon", Description = "Equip the new secondary weapon you purchased.", WaypointId = 359 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [425] = mission425 });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [425] = objs425 });

        _service.ActivateMission(_player, 425);
        var state425 = _service.GetPlayerMission(_player.PlayerId, 425);

        // Advance Order 0
        _service.AdvanceObjective(_player, 425, 1);
        Assert.Equal(1u, state425.CurrentStageOrder);

        // Interacting with garage advances Order 1
        _service.HandleClientUIEvent(_player, "terminal_garage");
        Assert.Equal(2u, state425.CurrentStageOrder);
        Assert.Equal((byte)1, state425.Objectives[3].Status);

        // Equipping weapon advances Order 2
        EquipSecondaryForTutorial();
        Assert.Equal((byte)2, state425.Objectives[3].Status);
        Assert.Contains(425u, _player.CharacterEntity.CompletedMissions);

        // 2. Mission 636: SIN Uplink interaction progression
        var mission636 = new Mission { Id = 636, IsAchievement = 0 };
        var objs636 = new List<MissionObjective>
        {
            new() { MissionId = 636, Order = 0, Name = "Return to the SIN Tower", Description = "Return to the SIN Tower", WaypointId = 181 },
            new() { MissionId = 636, Order = 1, Name = "Try Interfacing with SIN Uplink Again", Description = "Press 'E' to interact with the Copacabana SIN Uplink", WaypointId = 181 }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [636] = mission636 });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [636] = objs636 });

        _service.ActivateMission(_player, 636);
        var state636 = _service.GetPlayerMission(_player.PlayerId, 636);

        // Advance Order 0
        _service.AdvanceObjective(_player, 636, 1);
        Assert.Equal(1u, state636.CurrentStageOrder);

        // Interacting with SIN uplink advances Order 1
        _service.HandleClientUIEvent(_player, "sin_uplink");
        Assert.Equal((byte)2, state636.Objectives[2].Status);
        Assert.Contains(636u, _player.CharacterEntity.CompletedMissions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("malicious_unrecognized_ui_event_xyz")]
    public void HandleClientUIEvent_InvalidOrUnknownEvent_DoesNotCorruptState(string? invalidEvent)
    {
        var mission = new Mission { Id = 425, IsAchievement = 0 };
        var objs = new List<MissionObjective>
        {
            new() { MissionId = 425, Order = 0, Name = "Proceed to the Battleframe Garage", Description = "Proceed to the Battleframe Garage" }
        };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [425] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [425] = objs });

        _service.ActivateMission(_player, 425);
        var state = _service.GetPlayerMission(_player.PlayerId, 425);
        Assert.Equal(0u, state.CurrentStageOrder);

        _service.HandleClientUIEvent(_player, invalidEvent);

        // State remains unaffected
        Assert.Equal(0u, state.CurrentStageOrder);
        Assert.DoesNotContain(425u, _player.CharacterEntity.CompletedMissions);
    }

    private void EquipSecondaryForTutorial()
    {
        _player.Inventory.LoadHardcodedInventory();
        var loadoutId = _player.Inventory.GetLoadoutIds().First();
        _player.CharacterEntity.CurrentLoadout = new GameServer.Data.CharacterLoadout(_player.Inventory.GetLoadoutReferenceData(loadoutId));
        var sdbId = _player.CharacterEntity.CurrentLoadout.SlottedItems[GameServer.Data.LoadoutSlotType.Secondary];
        var guid = _player.Inventory.Items.Values.First(i => i.SdbId == sdbId).GUID;
        Assert.True(_player.Inventory.TryEquipItemByGUID(loadoutId, GameServer.Data.LoadoutSlotType.Secondary, guid));
        _service.HandleGearEquipped(_player, loadoutId, GameServer.Data.LoadoutSlotType.Secondary, guid);
    }

    [Theory]
    [InlineData(425u, 0u, "terminal_garage")]
    [InlineData(425u, 1u, "garage")]
    [InlineData(425u, 1u, "unlock_secondary_weapon_slot")]
    [InlineData(425u, 2u, "equip_item")]
    [InlineData(425u, 2u, "equip_secondary_weapon")]
    [InlineData(469u, 1u, "sin_uplink")]
    [InlineData(636u, 1u, "terminal_sin")]
    public void Tutorial_UntrustedClientReceiptCannotReplaceServerAction(uint missionId, uint order, string receipt)
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [missionId] = new() { Id = missionId } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [missionId] = [new() { MissionId = missionId, Order = order,
                Name = order == 2 ? "Equip Secondary Weapon" : "Interface with the SIN tower or Garage",
                Description = "Interact with the Garage or SIN uplink." }]
        });
        _service.ActivateMission(_player, missionId);
        var state = _service.GetPlayerMission(_player.PlayerId, missionId);
        state.ActivatedAtMs = 0;
        _service.HandleClientUIReceipt(_player, receipt);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.DoesNotContain(missionId, _player.CharacterEntity.CompletedMissions);
    }

    [Theory]
    [InlineData("primary")]
    [InlineData("inactive")]
    [InlineData("unequip")]
    [InlineData("unowned")]
    public void GarageTutorial_RejectsEquipmentWithoutActiveSecondaryWeapon(string operation)
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [425] = new() { Id = 425 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [425] = [new() { MissionId = 425, Order = 2, Name = "Equip Your New Secondary Weapon" }]
        });
        _service.ActivateMission(_player, 425);
        _player.Inventory.LoadHardcodedInventory();
        var loadoutIds = _player.Inventory.GetLoadoutIds();
        var activeId = loadoutIds.First();
        _player.CharacterEntity.CurrentLoadout = new GameServer.Data.CharacterLoadout(_player.Inventory.GetLoadoutReferenceData(activeId));
        var slot = operation == "primary" ? GameServer.Data.LoadoutSlotType.Primary : GameServer.Data.LoadoutSlotType.Secondary;
        var id = operation == "inactive" ? loadoutIds.Last() : activeId;
        var sdbId = _player.Inventory.GetLoadoutReferenceData(id).SlottedItemsPvE[slot];
        var guid = operation == "unequip" ? 0ul : operation == "unowned" ? ulong.MaxValue : _player.Inventory.Items.Values.First(i => i.SdbId == sdbId).GUID;
        if (operation != "unowned")
        {
            Assert.True(_player.Inventory.TryEquipItemByGUID(id, slot, guid));
        }
        _service.HandleGearEquipped(_player, id, slot, guid);
        Assert.Equal((byte)1, _service.GetPlayerMission(_player.PlayerId, 425).Objectives[1].Status);
        Assert.DoesNotContain(425u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void CompleteMission_SendsCleanDisplayRewardsWithoutBogusKillStat()
    {
        var charEntity = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = charEntity;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, charEntity);

        var mission = new Mission { Id = 555, LocalizedNameId = 9999, Points = 2500, IsAchievement = 0 };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [555] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [555] = [] });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [555] = [] });

        _service.ActivateMission(_player, 555);
        _player.SequencedMessages.Clear();

        uint initialCrystite = _player.Inventory.GetResourceQuantity(10);
        uint initialXp = charEntity.ProgressionXp;

        bool completed = _service.CompleteMission(_player, 555);

        Assert.True(completed);
        Assert.Equal(initialXp + 2500, charEntity.ProgressionXp);
        // SDB has 0 rewards, so no fake Crystite should be added!
        Assert.Equal(initialCrystite, _player.Inventory.GetResourceQuantity(10));

        var rewardMsg = _player.SequencedMessages
            .Select(m =>
            {
                try
                {
                    var msg = new AeroMessages.GSS.Character.Event.DisplayRewards();
                    msg.Unpack(m.Span[13..]);
                    return msg;
                }
                catch { return null; }
            })
            .FirstOrDefault(m => m != null);

        Assert.NotNull(rewardMsg);
        Assert.Empty(rewardMsg.Stats);
        Assert.Equal((byte)0, rewardMsg.ScreenType);
        Assert.Equal(2500u, rewardMsg.Experience);
        Assert.Empty(rewardMsg.Rewards1);
    }

    [Fact]
    public void CompleteMission_CanonicalTutorialGarage_AwardsExact500XpAnd50Crystite()
    {
        var charEntity = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = charEntity;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, charEntity);

        // Mission 425 has 0 Points and 0 rows in SDB
        var mission = new Mission { Id = 425, LocalizedNameId = 11861, Points = 0, IsAchievement = 0 };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [425] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [425] = [] });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [425] = [] });

        _service.ActivateMission(_player, 425);
        _player.SequencedMessages.Clear();

        uint initialCrystite = _player.Inventory.GetResourceQuantity(10);
        uint initialXp = charEntity.ProgressionXp;

        bool completed = _service.CompleteMission(_player, 425);

        Assert.True(completed);
        Assert.Equal(initialXp + 500, charEntity.ProgressionXp);
        Assert.Equal(initialCrystite + 50, _player.Inventory.GetResourceQuantity(10));

        var rewardMsg = _player.SequencedMessages
            .Select(m =>
            {
                try
                {
                    var msg = new AeroMessages.GSS.Character.Event.DisplayRewards();
                    msg.Unpack(m.Span[13..]);
                    return msg;
                }
                catch { return null; }
            })
            .FirstOrDefault(m => m != null);

        Assert.NotNull(rewardMsg);
        Assert.Empty(rewardMsg.Stats);
        Assert.Equal((byte)0, rewardMsg.ScreenType);
        Assert.Equal(500u, rewardMsg.Experience);
        Assert.Single(rewardMsg.Rewards1);
        Assert.Equal(10u, rewardMsg.Rewards1[0].SdbId);
        Assert.Equal(50, rewardMsg.Rewards1[0].Quantity);
    }

    [Fact]
    public void CompleteMission_CanonicalTutorialUplink_AwardsExact250XpAnd10Crystite()
    {
        var charEntity = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = charEntity;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, charEntity);

        // Mission 469 has 0 Points and 0 rows in SDB
        var mission = new Mission { Id = 469, LocalizedNameId = 11861, Points = 0, IsAchievement = 0 };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [469] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [469] = [] });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [469] = [] });

        _service.ActivateMission(_player, 469);
        _player.SequencedMessages.Clear();

        uint initialCrystite = _player.Inventory.GetResourceQuantity(10);
        uint initialXp = charEntity.ProgressionXp;

        bool completed = _service.CompleteMission(_player, 469);

        Assert.True(completed);
        Assert.Equal(initialXp + 250, charEntity.ProgressionXp);
        Assert.Equal(initialCrystite + 10, _player.Inventory.GetResourceQuantity(10));

        var rewardMsg = _player.SequencedMessages
            .Select(m =>
            {
                try
                {
                    var msg = new AeroMessages.GSS.Character.Event.DisplayRewards();
                    msg.Unpack(m.Span[13..]);
                    return msg;
                }
                catch { return null; }
            })
            .FirstOrDefault(m => m != null);

        Assert.NotNull(rewardMsg);
        Assert.Empty(rewardMsg.Stats);
        Assert.Equal((byte)0, rewardMsg.ScreenType);
        Assert.Equal(250u, rewardMsg.Experience);
        Assert.Single(rewardMsg.Rewards1);
        Assert.Equal(10u, rewardMsg.Rewards1[0].SdbId);
        Assert.Equal(10, rewardMsg.Rewards1[0].Quantity);
    }

    [Fact]
    public void CompleteMission_CanonicalTutorialThumper_Awards2000Xp200CrystiteAndStockPersonalThumper()
    {
        var charEntity = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = charEntity;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, charEntity);

        // Mission 473 awards 2000 XP, 200 Crystite, and 1x Stock Personal Thumper (ID 75117)
        var mission = new Mission { Id = 473, LocalizedNameId = 11861, Points = 0, IsAchievement = 0 };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [473] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [473] = [] });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [473] = [] });

        _service.ActivateMission(_player, 473);
        _player.SequencedMessages.Clear();

        uint initialCrystite = _player.Inventory.GetResourceQuantity(10);
        uint initialXp = charEntity.ProgressionXp;

        bool completed = _service.CompleteMission(_player, 473);

        Assert.True(completed);
        Assert.Equal(initialXp + 2000, charEntity.ProgressionXp);
        Assert.Equal(initialCrystite + 200, _player.Inventory.GetResourceQuantity(10));

        var rewardMsg = _player.SequencedMessages
            .Select(m =>
            {
                try
                {
                    var msg = new AeroMessages.GSS.Character.Event.DisplayRewards();
                    msg.Unpack(m.Span[13..]);
                    return msg;
                }
                catch { return null; }
            })
            .FirstOrDefault(m => m != null);

        Assert.NotNull(rewardMsg);
        Assert.Empty(rewardMsg.Stats);
        Assert.Equal((byte)0, rewardMsg.ScreenType);
        Assert.Equal(2000u, rewardMsg.Experience);
        Assert.Equal(2, rewardMsg.Rewards1.Length);
        Assert.Contains(rewardMsg.Rewards1, r => r.SdbId == 10 && r.Quantity == 200);
        Assert.Contains(rewardMsg.Rewards1, r => r.SdbId == 75117 && r.Quantity == 1);
    }

    [Fact]
    public void CompleteMission_Sends_RewardInfo_With_FromMission_RewardType()
    {
        var charEntity = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = charEntity;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, charEntity);

        var mission = new Mission { Id = 777, LocalizedNameId = 11861, Points = 3000, IsAchievement = 0 };
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [777] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [777] = [] });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>> { [777] = [] });

        _service.ActivateMission(_player, 777);
        _player.SequencedMessages.Clear();

        bool completed = _service.CompleteMission(_player, 777);
        Assert.True(completed);

        var rewardInfoMsg = _player.SequencedMessages
            .Select(m =>
            {
                try
                {
                    var msg = new AeroMessages.GSS.Character.Event.RewardInfo();
                    msg.Unpack(m.Span[13..]);
                    return msg;
                }
                catch
                {
                    return null;
                }
            })
            .FirstOrDefault(m => m != null);

        Assert.NotNull(rewardInfoMsg);
        Assert.Equal((byte)XpRewardType.FromMission, rewardInfoMsg.RewardType);
        Assert.Equal(3000u, rewardInfoMsg.RewardValue);
    }

    [Fact]
    public void SyncJobBoard_MapMarkerHasZeroEncounterId_ToPreventClientLuaAssert()
    {
        _shard.ZoneId = 448;
        var charEntity = new CharacterEntity(_shard, 1002) { Player = _player };
        _player.CharacterEntity = charEntity;

        _service.InitializePlayerMissions(_player);

        // Job board marker is registered with key 3046
        Assert.True(charEntity.HasMapMarker(3046));

        // Verify SpawnPose has bit 10 set (0x0400) to trigger client ON_PLAYER_READY
        Assert.Equal(0x1400, charEntity.SpawnPose.MovementState);
        Assert.NotEqual(0, charEntity.SpawnPose.MovementState & 0x0400);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Talk to Officer", false)]
    [InlineData("Speak with Reyes", false)]
    [InlineData("Interact with terminal", false)]
    [InlineData("Travel to Copacabana", false)]
    [InlineData("Collect 5 Crystite Samples", false)]
    [InlineData("Equip secondary weapon", false)]
    [InlineData("Craft Battleframe Core", false)]
    [InlineData("Unlock Battleframe Skill", false)]
    [InlineData("Investigate nuclear reactor", false)]
    [InlineData("Report Chosen defeat to Commander", false)]
    [InlineData("Kill 5 Aranhas", true)]
    [InlineData("Defeat Chosen Patrol", true)]
    [InlineData("Eliminate Chosen Commander", true)]
    [InlineData("Destroy 3 Hives", true)]
    [InlineData("Clear the Outpost", true)]
    [InlineData("Exterminate Infestation", true)]
    [InlineData("Slay 10 Threshers", true)]
    [InlineData("Hunt Culex in the Swamp", true)]
    [InlineData("Kill 5 Chosen using Plasma Cannon", true)]
    [InlineData("Eliminate Chosen breach squad", true)]
    // PIN RECONSTRUCTION FIX (BUG-0079): defending is a timed objective, not a kill objective.
    // Treating it as one meant "Defend the Accord's Thumpers for 3 Minutes" (mission 473) completed
    // on the first unrelated kill anywhere in the zone. See ObjectiveTriggerTests.
    [InlineData("Defend the generator from attackers", false)]
    public void IsKillObjective_DistinguishesKillFromNonKillObjectives_AndRejectsEmpty(string? title, bool expected)
    {
        bool result = MissionService.IsKillObjective(title!);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void CharacterDiedEvent_AdvancesKillObjective_EvenWhenPrecededByNonKillObjective()
    {
        var mission = new Mission { Id = 777, IsAchievement = 0 };
        var objs = new List<MissionObjective>
        {
            new() { MissionId = 777, Order = 0, Name = "Search the Outpost", Description = "Search the Outpost" },
            new() { MissionId = 777, Order = 0, Name = "Kill 5 Chosen", Description = "Eliminate attacking Chosen" }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [777] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [777] = objs });

        _service.ActivateMission(_player, 777);
        var state = _service.GetPlayerMission(_player.PlayerId, 777);

        Assert.Equal(2, state.Objectives.Count);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal((byte)1, state.Objectives[2].Status);

        var npc = new CharacterEntity(_shard, 2002) { TypeId = 1196, LastAttacker = _player.CharacterEntity };

        // PIN RECONSTRUCTION FIX (BUG-0079): kill credit is now faction-aware, so the victim of a
        // "Kill 5 Chosen" objective has to actually be Chosen. The fixture never set a faction.
        npc.SetHostilityInfo(new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 2
        });

        // Round 8: "Kill 5 Chosen" now needs the five kills its text asks for.
        Assert.Equal(5u, state.Objectives[2].TargetCount);
        for (int i = 0; i < 5; i++)
        {
            _shard.EventBus.Publish(new CharacterDiedEvent(npc));
        }

        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal((byte)2, state.Objectives[2].Status);
    }

    [Fact]
    public void ActivateMission_WithSdbVariableTokens_FormatsDisplayStringsCorrectly()
    {
        var mission = new Mission { Id = 472, IsAchievement = 0 };
        var objs = new List<MissionObjective>
        {
            new() { MissionId = 472, Order = 0, Name = "Plant Explosives on Strifebringers ({37528}/{37527})", Description = "Destroy the Chosen Strifebringers ({37528}/{37527})" }
        };

        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [472] = mission });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [472] = objs });

        _service.ActivateMission(_player, 472);
        var state = _service.GetPlayerMission(_player.PlayerId, 472);

        Assert.Single(state.Objectives);
        Assert.Equal("Plant Explosives on Strifebringers (0/3)", state.Objectives[1].Title);
        Assert.Equal("Destroy the Chosen Strifebringers (0/3)", state.Objectives[1].Description);
        Assert.Equal("Destroy the Chosen Strifebringers (0/3)", state.Objectives[1].ProgressText);
    }
}


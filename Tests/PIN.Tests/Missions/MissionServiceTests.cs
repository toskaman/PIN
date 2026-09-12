using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Generic;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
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
        Assert.Equal(1u, obj1.ObjectiveIdx);
        Assert.Equal("Kill 5 Aranhas", obj1.TextObjectiveTitle);

        var obj2 = new MissionObjectiveUpdated();
        obj2.Unpack(_player.SequencedMessages.ElementAt(3).Span[13..]);
        Assert.Equal(501ul, obj2.MissionId);
        Assert.Equal(2u, obj2.ObjectiveIdx);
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
        Assert.Equal(1u, msg.ObjectiveIdx);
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

        // Packets: MissionObjectiveUpdated (completed), MissionStatusChanged (3 = completed) = 2 packets
        Assert.Equal(2, _player.SequencedMessages.Count);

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
}

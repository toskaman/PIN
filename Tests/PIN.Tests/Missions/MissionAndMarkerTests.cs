using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;
using MissionAndMarkerController = GameServer.Controllers.Character.MissionAndMarkerController;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public class MissionAndMarkerTests : IDisposable
{
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly TestNetworkClient _client;
    private readonly MissionAndMarkerController _controller;

    public MissionAndMarkerTests()
    {
        _shard = new FakeShard();
        _player = new TestPlayer();
        _client = new TestNetworkClient(_shard);
        _controller = new MissionAndMarkerController();
        _controller.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());
    }

    public void Dispose()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());
    }

    [Fact]
    public void RequestAllAchievements_WhenNoAchievements_SendsEmptyAndTotalPoints()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());

        _controller.RequestAllAchievements(_client, _player, _player.EntityId, default);

        Assert.Equal(2, _client.SequencedMessages.Count);

        var firstPacket = _client.SequencedMessages.ElementAt(0);
        var achievements = new Achievements();
        achievements.Unpack(firstPacket.Span[13..]);
        Assert.Empty(achievements.Data);

        var secondPacket = _client.SequencedMessages.ElementAt(1);
        var totalPoints = new TotalAchievementPoints();
        totalPoints.Unpack(secondPacket.Span[13..]);
        Assert.Equal(0u, totalPoints.Points);
    }

    [Fact]
    public void RequestAllAchievements_WhenLargeSet_ChunksBatchesOf250()
    {
        var testMissions = new Dictionary<uint, Mission>();
        for (uint i = 1; i <= 600; i++)
        {
            testMissions[i] = new Mission
            {
                Id = i,
                IsAchievement = 1
            };
        }

        SDBInterface.SetMissionsForTesting(testMissions);

        _controller.RequestAllAchievements(_client, _player, _player.EntityId, default);

        // 600 achievements chunked at 250 -> 250 + 250 + 100 = 3 chunks + 1 TotalAchievementPoints = 4 packets
        Assert.Equal(4, _client.SequencedMessages.Count);

        var chunk1 = new Achievements();
        chunk1.Unpack(_client.SequencedMessages.ElementAt(0).Span[13..]);
        Assert.Equal(250, chunk1.Data.Length);
        Assert.Equal(1u, chunk1.Data[0].AchievementId);
        Assert.Equal(250u, chunk1.Data[249].AchievementId);

        var chunk2 = new Achievements();
        chunk2.Unpack(_client.SequencedMessages.ElementAt(1).Span[13..]);
        Assert.Equal(250, chunk2.Data.Length);
        Assert.Equal(251u, chunk2.Data[0].AchievementId);
        Assert.Equal(500u, chunk2.Data[249].AchievementId);

        var chunk3 = new Achievements();
        chunk3.Unpack(_client.SequencedMessages.ElementAt(2).Span[13..]);
        Assert.Equal(100, chunk3.Data.Length);
        Assert.Equal(501u, chunk3.Data[0].AchievementId);
        Assert.Equal(600u, chunk3.Data[99].AchievementId);

        var totalPointsPacket = _client.SequencedMessages.ElementAt(3);
        var totalPoints = new TotalAchievementPoints();
        totalPoints.Unpack(totalPointsPacket.Span[13..]);
        Assert.Equal(0u, totalPoints.Points);
    }

    [Fact]
    public void RequestAchievementStatus_ReturnsSingleAchievementData()
    {
        var request = new RequestAchievementStatus { AchievementId = 42 };
        request.SerializeToMemory(out var mem);
        var packet = new GamePacket(new GamePacketHeader(), mem);

        _controller.RequestAchievementStatus(_client, _player, _player.EntityId, packet);

        Assert.Single(_client.SequencedMessages);

        var statusPacket = _client.SequencedMessages.First();
        var achievements = new Achievements();
        achievements.Unpack(statusPacket.Span[13..]);
        Assert.Single(achievements.Data);
        Assert.Equal(42u, achievements.Data[0].AchievementId);
        Assert.Equal((byte)0, achievements.Data[0].Completed);
    }

    [Fact]
    public void TryResumeTutorialChain_SendsTutorialStateInitializeEvt()
    {
        _controller.TryResumeTutorialChain(_client, _player, _player.EntityId, default);

        Assert.Single(_client.SequencedMessages);

        var packet = _client.SequencedMessages.First();
        var evt = new TutorialStateInitializeEvt();
        evt.Unpack(packet.Span[13..]);
        Assert.Empty(evt.Data);
    }

    [Fact]
    public void CharacterEntity_AddMapMarker_AllocatesAndRecyclesSlots()
    {
        var entity = new CharacterEntity(_shard, 1001);

        var idx0 = entity.AddMapMarker(new PersonalMapMarkerData { EncounterId = new EntityId { Backing = 10 } });
        var idx1 = entity.AddMapMarker(new PersonalMapMarkerData { EncounterId = new EntityId { Backing = 20 } });
        var idx2 = entity.AddMapMarker(new PersonalMapMarkerData { EncounterId = new EntityId { Backing = 10 } });

        Assert.Equal(0, idx0);
        Assert.Equal(1, idx1);
        Assert.Equal(2, idx2);

        // Remove slot 1, next add must reuse slot 1
        entity.RemoveMapMarker(1);
        var idxReused = entity.AddMapMarker(new PersonalMapMarkerData { EncounterId = new EntityId { Backing = 30 } });
        Assert.Equal(1, idxReused);

        // Remove by encounter id 10, frees slot 0 and slot 2
        entity.RemoveEncounterMapMarkers(10);
        var idxNext = entity.AddMapMarker(new PersonalMapMarkerData { EncounterId = new EntityId { Backing = 40 } });
        Assert.Equal(0, idxNext);

        // Clear all markers and fill all 64 slots
        entity.ClearMapMarkers();
        for (int i = 0; i < 64; i++)
        {
            var idx = entity.AddMapMarker(new PersonalMapMarkerData { EncounterId = new EntityId { Backing = (ulong)(100 + i) } });
            Assert.Equal((byte)i, idx);
        }

        // Exceed capacity: should not crash and fall back to slot 63
        var overflowIdx = entity.AddMapMarker(new PersonalMapMarkerData { EncounterId = new EntityId { Backing = 9999 } });
        Assert.Equal(63, overflowIdx);
    }

    [Fact]
    public void SendMissionsAvailable_DispatchesMessage()
    {
        _controller.SendMissionsAvailable(_client, _player.EntityId, 501, 2);
        Assert.Single(_client.SequencedMessages);
        var packet = _client.SequencedMessages.First();
        var msg = new MissionsAvailable();
        msg.Unpack(packet.Span[13..]);
        Assert.Single(msg.Missions);
        Assert.Equal(501u, msg.Missions[0].MissionId);
        Assert.Equal((byte)2, msg.Missions[0].MissionAvailability);
    }

    [Fact]
    public void SendMissionActivationAck_DispatchesMessage()
    {
        _controller.SendMissionActivationAck(_client, _player.EntityId, 501);
        Assert.Single(_client.SequencedMessages);
        var packet = _client.SequencedMessages.First();
        var msg = new MissionActivationAck();
        msg.Unpack(packet.Span[13..]);
        Assert.Equal(501u, msg.MissionId);
    }

    [Fact]
    public void SendMissionObjectiveUpdated_DispatchesProgress()
    {
        _controller.SendMissionObjectiveUpdated(_client, _player.EntityId, 501, 1, "Kill Aranhas", "3/5", 1, 0.6f);
        Assert.Single(_client.SequencedMessages);
        var packet = _client.SequencedMessages.First();
        var msg = new MissionObjectiveUpdated();
        msg.Unpack(packet.Span[13..]);
        Assert.Equal(501ul, msg.MissionId);
        Assert.Equal(1u, msg.ObjectiveIdx);
        Assert.Equal("Kill Aranhas", msg.TextObjectiveTitle);
        Assert.Equal("3/5", msg.TextObjectiveProgress);
        Assert.Equal((byte)1, msg.Status);
        Assert.Equal(0.6f, msg.Unk3);
    }

    [Fact]
    public void SendMissionStatusChanged_DispatchesStatus()
    {
        _controller.SendMissionStatusChanged(_client, _player.EntityId, 501, 2);
        Assert.Single(_client.SequencedMessages);
        var packet = _client.SequencedMessages.First();
        var msg = new MissionStatusChanged();
        msg.Unpack(packet.Span[13..]);
        Assert.Equal(501ul, msg.MissionId);
        Assert.Equal((byte)2, msg.Status);
    }
}

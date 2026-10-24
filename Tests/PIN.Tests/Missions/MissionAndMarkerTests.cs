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
using System.Numerics;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;
using GenericShard = GameServer.Controllers.GenericShard;
using MissionAndMarkerController = GameServer.Controllers.Character.MissionAndMarkerController;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public class MissionAndMarkerTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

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
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    [Fact]
    public void RequestAllAchievements_WhenNoAchievements_SendsEmptyAchievements()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());

        _controller.RequestAllAchievements(_client, _player, _player.EntityId, default);

        Assert.Equal(1, _client.SequencedMessages.Count);

        var firstPacket = _client.SequencedMessages.ElementAt(0);
        var achievements = new Achievements();
        achievements.Unpack(firstPacket.Span[13..]);
        Assert.Empty(achievements.Data);
    }

    [Fact]
    public void RequestAllAchievements_WhenLargeSet_ChunksBatchesOf100()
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

        // 600 achievements chunked at 100 -> exactly 6 chunks
        Assert.Equal(6, _client.SequencedMessages.Count);

        for (int b = 0; b < 6; b++)
        {
            var chunk = new Achievements();
            chunk.Unpack(_client.SequencedMessages.ElementAt(b).Span[13..]);
            Assert.Equal(100, chunk.Data.Length);
            Assert.Equal((uint)(b * 100 + 1), chunk.Data[0].AchievementId);
            Assert.Equal((uint)((b + 1) * 100), chunk.Data[99].AchievementId);
        }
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

    [Fact]
    public void UnlockAchievement_UpdatesSet_IncrementsPoints_AndDispatchesPackets()
    {
        var testMissions = new Dictionary<uint, Mission>
        {
            [100] = new Mission { Id = 100, IsAchievement = 1, Points = 25 }
        };
        SDBInterface.SetMissionsForTesting(testMissions);

        var character = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = character;

        Assert.Empty(character.CompletedAchievements);
        Assert.Equal(0u, character.TotalAchievementPoints);

        var result = character.UnlockAchievement(100);
        Assert.True(result);
        Assert.Contains(100u, character.CompletedAchievements);
        Assert.Equal(25u, character.TotalAchievementPoints);

        Assert.Single(_player.SequencedMessages);

        var firstPacket = _player.SequencedMessages.ElementAt(0);
        var unlocked = new AchievementUnlocked();
        unlocked.Unpack(firstPacket.Span[13..]);
        Assert.Equal(100ul, unlocked.AchievementId);

        var duplicate = character.UnlockAchievement(100);
        Assert.False(duplicate);
        Assert.Equal(25u, character.TotalAchievementPoints);
    }

    [Fact]
    public void RequestAllAchievements_WithCompletedAchievements_ReturnsCompletedFlag()
    {
        var testMissions = new Dictionary<uint, Mission>
        {
            [100] = new Mission { Id = 100, IsAchievement = 1, Points = 25 },
            [101] = new Mission { Id = 101, IsAchievement = 1, Points = 50 }
        };
        SDBInterface.SetMissionsForTesting(testMissions);

        var character = new CharacterEntity(_shard, 1001) { Player = _player };
        _player.CharacterEntity = character;
        character.UnlockAchievement(100);
        _client.SequencedMessages.Clear();

        _controller.RequestAllAchievements(_client, _player, character.EntityId, default);

        Assert.Single(_client.SequencedMessages);
        var achievements = new Achievements();
        achievements.Unpack(_client.SequencedMessages.ElementAt(0).Span[13..]);
        Assert.Equal(2, achievements.Data.Length);
        Assert.Equal(100u, achievements.Data[0].AchievementId);
        Assert.Equal((byte)1, achievements.Data[0].Completed);
        Assert.Equal(101u, achievements.Data[1].AchievementId);
        Assert.Equal((byte)0, achievements.Data[1].Completed);
    }

    [Fact]
    public void TrailRequest_WithExplicitDestination_GeneratesTrailAndSendsTrailResponse()
    {
        var genericController = new GenericShard();
        genericController.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        var origin = new Vector3(100, 200, 10);
        var destination = new Vector3(150, 250, 10);

        var req = new TrailRequest
        {
            Id = 42,
            Unk2 = 0,
            Origin = origin,
            Destination = destination
        };

        byte[] buffer = new byte[64];
        int size = req.Pack(buffer.AsSpan());
        var packet = new GamePacket(default, buffer.AsMemory(0, size));

        _client.SequencedMessages.Clear();
        genericController.TrailRequest(_client, _player, 0, packet);

        Assert.Single(_client.SequencedMessages);
        var trailPacket = _client.SequencedMessages.First();
        var trail = new Trail();
        trail.Unpack(trailPacket.Span[13..]);

        Assert.Equal(42u, trail.Unk1);
        Assert.Equal((byte)0, trail.Unk2);
        Assert.NotEmpty(trail.Points);
        Assert.Equal(destination, trail.Points[^1]);
    }

    [Fact]
    public void TrailRequest_CopacabanaGarageToSinTower_GeneratesDenseWaypointsAlongRoad()
    {
        var genericController = new GenericShard();
        genericController.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        var origin = new Vector3(-421.7f, -395.3f, 449.4f); // Copacabana Garage
        var destination = new Vector3(-312.55f, -416.05f, 417.76f); // Copacabana SIN Tower

        var req = new TrailRequest
        {
            Id = 88,
            Unk2 = 0,
            Origin = origin,
            Destination = destination
        };

        byte[] buffer = new byte[64];
        int size = req.Pack(buffer.AsSpan());
        var packet = new GamePacket(default, buffer.AsMemory(0, size));

        _client.SequencedMessages.Clear();
        genericController.TrailRequest(_client, _player, 0, packet);

        Assert.Single(_client.SequencedMessages);
        var trailPacket = _client.SequencedMessages.First();
        var trail = new Trail();
        trail.Unpack(trailPacket.Span[13..]);

        Assert.Equal(88u, trail.Unk1);
        Assert.True(trail.Points.Length >= 20, $"Expected dense ground-conforming points, got {trail.Points.Length}");
        Assert.Equal(destination, trail.Points[^1]);
    }

    [Fact]
    public void TrailRequest_WithClearMode_SendsEmptyPoints()
    {
        var genericController = new GenericShard();
        genericController.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        var req = new TrailRequest
        {
            Id = 99,
            Unk2 = 2, // Clear mode
            Origin = Vector3.Zero,
            Destination = Vector3.Zero
        };

        byte[] buffer = new byte[64];
        int size = req.Pack(buffer.AsSpan());
        var packet = new GamePacket(default, buffer.AsMemory(0, size));

        _client.SequencedMessages.Clear();
        genericController.TrailRequest(_client, _player, 0, packet);

        Assert.Single(_client.SequencedMessages);
        var trailPacket = _client.SequencedMessages.First();
        var trail = new Trail();
        trail.Unpack(trailPacket.Span[13..]);

        Assert.Equal(99u, trail.Unk1);
        Assert.Equal((byte)2, trail.Unk2);
        Assert.Empty(trail.Points);
    }

    [Fact]
    public void TrailRequest_WithZeroDestination_ResolvesFromActiveMissionWaypoint()
    {
        var genericController = new GenericShard();
        genericController.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        var missionService = new GameServer.Systems.Missions.MissionService(_shard, _shard.EventBus);
        _shard.Missions = missionService;

        var waypoint = new FauFau.Util.CommmonDataTypes.Vector3 { x = 300, y = 400, z = 20 };
        var missionWaypoint = new MissionWaypoint
        {
            Id = 555,
            Location = waypoint
        };

        var waypoints = new Dictionary<uint, MissionWaypoint>
        {
            [555] = missionWaypoint
        };
        SDBInterface.SetMissionWaypointsForTesting(waypoints);

        var character = new CharacterEntity(_shard, 1001) { Player = _player };
        character.Position = new Vector3(10, 20, 30);
        character.ActiveMissionId = 777;
        _player.CharacterEntity = character;

        var playerMission = new GameServer.Systems.Missions.PlayerMissionState
        {
            MissionId = 777,
            Status = 2,
            CurrentStageOrder = 1
        };
        playerMission.Objectives[1] = new GameServer.Systems.Missions.ObjectiveProgress
        {
            ObjectiveIdx = 1,
            WaypointId = 555,
            Status = 1,
            Order = 1
        };

        missionService.SetPlayerMissionForTesting(_player.PlayerId, playerMission);

        var req = new TrailRequest
        {
            Id = 7,
            Unk2 = 0,
            Origin = Vector3.Zero,
            Destination = Vector3.Zero
        };

        byte[] buffer = new byte[64];
        int size = req.Pack(buffer.AsSpan());
        var packet = new GamePacket(default, buffer.AsMemory(0, size));

        _client.SequencedMessages.Clear();
        genericController.TrailRequest(_client, _player, 0, packet);

        Assert.Single(_client.SequencedMessages);
        var trailPacket = _client.SequencedMessages.First();
        var trail = new Trail();
        trail.Unpack(trailPacket.Span[13..]);

        Assert.Equal(7u, trail.Unk1);
        Assert.NotEmpty(trail.Points);
        Assert.Equal(new Vector3(300, 400, 20), trail.Points[^1]);
    }
}

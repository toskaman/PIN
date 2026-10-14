using System;
using System.Collections.Generic;
using System.IO;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public sealed class JumpjetWaypointAuthorityTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "jumpjet-waypoint-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly TestPlayer _player;
    private readonly MissionService _service;

    public JumpjetWaypointAuthorityTests()
    {
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Jumpjet QA\"}]");
        var shard = new FakeShard();
        _player = new TestPlayer(shard) { PlayerId = 1001, CharacterId = 2002 };
        var character = new CharacterEntity(shard, 2002);
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        var controller = new MissionAndMarkerController();
        controller.Init(_player, _player, shard, new LoggerConfiguration().CreateLogger());
        _service = new MissionService(shard, shard.EventBus);
        shard.Missions = _service;
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [475] = new() { Id = 475 } });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
    }

    [Theory]
    [InlineData(1u, false)]
    [InlineData(2u, false)]
    [InlineData(3u, false)]
    [InlineData(4u, false)]
    [InlineData(5u, false)]
    [InlineData(6u, false)]
    [InlineData(1u, true)]
    [InlineData(2u, true)]
    [InlineData(3u, true)]
    [InlineData(4u, true)]
    [InlineData(5u, true)]
    [InlineData(6u, true)]
    public void JumpjetUsage_DoesNotProveReachingRouteWaypoint(uint stage, bool clientReceipt)
    {
        // prod-1962 475 has route waypoints487..492; the jumpjet description is
        // a navigation instruction, not proof that the destination was reached.
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [475] = [new() { MissionId = 475, Order = stage, WaypointId = 486 + stage,
                Name = "Travel to Waypoint " + stage, Description = "Use jumpjets to navigate up to the waypoint" },
                new() { MissionId = 475, Order = stage + 1, Name = "Return to officer" }]
        });
        Assert.True(_service.ActivateMission(_player, 475));
        var state = _service.GetPlayerMission(_player.PlayerId, 475);
        state.ActivatedAtMs = 0;
        if (clientReceipt) _service.HandleClientUIReceipt(_player, "jumpjet");
        else _service.HandleClientUIEvent(_player, "jumpjet");
        Assert.Equal(stage, state.CurrentStageOrder);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal(0u, state.Objectives[1].CurrentCount);
        Assert.DoesNotContain(475u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void JumpjetLesson_AdvancesOnlyLessonAndLeavesRouteWaypointActive()
    {
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [475] = [new() { MissionId = 475, Order = 0, Name = "Jumpjet Intro" },
                new() { MissionId = 475, Order = 1, WaypointId = 487, Name = "Travel to Waypoint 1",
                    Description = "Use jumpjets to navigate up to the waypoint" },
                new() { MissionId = 475, Order = 2, Name = "Return to officer" }]
        });
        Assert.True(_service.ActivateMission(_player, 475));
        var state = _service.GetPlayerMission(_player.PlayerId, 475);
        state.ActivatedAtMs = 0;
        _service.HandleClientUIEvent(_player, "jumpjet");
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Equal((byte)1, state.Objectives[2].Status);
        Assert.Equal(0u, state.Objectives[2].CurrentCount);
        Assert.DoesNotContain(475u, _player.CharacterEntity.CompletedMissions);
    }

    public void Dispose()
    {
        LocalCharacterPersistence.FlushMissionWritesAsync(2002).GetAwaiter().GetResult();
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        _guard.Dispose();
        File.Delete(_path);
        File.Delete(_path + ".tmp");
    }
}

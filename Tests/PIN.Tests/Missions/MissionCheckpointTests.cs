using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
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
public sealed class MissionCheckpointTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "mission-checkpoint-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly FakeShard _shard = new();
    private readonly TestPlayer _player;
    private MissionService _service;

    public MissionCheckpointTests()
    {
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Checkpoint QA\",\"ActiveMissionId\":0}]");
        _player = new TestPlayer(_shard) { PlayerId = 1001, CharacterId = 2002 };
        _shard.Clients[_player.SocketId] = _player;
        var character = new CharacterEntity(_shard, 2002);
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        var controller = new MissionAndMarkerController();
        controller.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [90001] = new() { Id = 90001 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [90001] = [new() { MissionId = 90001, Order = 0, Name = "Reach terminal" },
                       new() { MissionId = 90001, Order = 1, Name = "Kill 5 Chosen" },
                       new() { MissionId = 90001, Order = 1, Name = "Activate reactor" },
                       new() { MissionId = 90001, Order = 2, Name = "Return to officer" }]
        });
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
    }

    private async Task Drain()
    {
        Assert.True(await LocalCharacterPersistence.FlushMissionWritesAsync(2002));
    }

    private async Task Restart()
    {
        await Drain();
        _shard.Clients[_player.SocketId] = _player;
        var record = LocalCharacterPersistence.LoadCharacter(2002)!;
        _player.CharacterEntity.ActiveMissionId = record.ActiveMissionId;
        _player.CharacterEntity.CompletedMissions.Clear();
        foreach (var id in record.CompletedMissions) _player.CharacterEntity.CompletedMissions.Add(id);
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        _service.InitializePlayerMissions(_player);
    }

    [Fact]
    public async Task Restart_RestoresStageParallelCountsButRejectsUnverifiedLegacyVictory()
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        _service.UpdateObjectiveProgress(_player, 90001, 2, 3, 5);
        _service.CompleteObjective(_player, 90001, 3);
        _service.GetPlayerMission(1001, 90001).InstanceEncounterWon = true;
        // Disconnect takes the final snapshot, including encounter flags changed between objectives.
        _shard.MigrateOut(_player);
        await Restart();
        var state = _service.GetPlayerMission(1001, 90001);
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal(3u, state.Objectives[2].CurrentCount);
        Assert.Equal(5u, state.Objectives[2].TargetCount);
        Assert.Equal((byte)2, state.Objectives[3].Status);
        Assert.False(state.InstanceEncounterWon);
        Assert.Equal((byte)0, state.Objectives[4].Status);
    }

    [Fact]
    public async Task Abort_FollowedByRestart_DoesNotRestoreAbortedProgress()
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        _service.AbortMission(_player, 90001);
        await Restart();
        Assert.DoesNotContain(_service.GetPlayerMissions(1001), m => m.MissionId == 90001);
        Assert.Equal(0u, LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionId);
    }

    [Fact]
    public async Task Complete_FollowedByRestart_DoesNotRestoreCompletedProgress()
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        _service.CompleteMission(_player, 90001);
        await Restart();
        Assert.DoesNotContain(_service.GetPlayerMissions(1001), m => m.MissionId == 90001);
        Assert.Contains(90001u, LocalCharacterPersistence.LoadCharacter(2002)!.CompletedMissions);
    }

    [Fact]
    public async Task LegacySaveWithoutCheckpoint_StartsSavedMissionAtFirstStage()
    {
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Legacy QA\",\"ActiveMissionId\":90001}]");
        await Restart();
        var state = _service.GetPlayerMission(1001, 90001);
        Assert.Equal(0u, state.CurrentStageOrder);
        Assert.Equal((byte)1, state.Objectives[1].Status);
    }

    [Fact]
    public async Task ChangedObjectiveSchema_DoesNotApplyOldCheckpointToNewContent()
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        await Drain();
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        { [90001] = [new() { MissionId = 90001, Order = 0, Name = "Different interaction" }] });
        await Restart();
        Assert.Equal(0u, _service.GetPlayerMission(1001, 90001).CurrentStageOrder);
        Assert.Equal((byte)1, _service.GetPlayerMission(1001, 90001).Objectives[1].Status);
    }

    [Fact]
    public async Task ProgressBurst_ThenAbort_CannotResurrectAnOlderPendingCheckpoint()
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        for (uint count = 1; count < 200; count++)
            _service.UpdateObjectiveProgress(_player, 90001, 2, count, 1000);
        _service.AbortMission(_player, 90001);
        await Drain();
        var saved = LocalCharacterPersistence.LoadCharacter(2002)!;
        Assert.Equal(0u, saved.ActiveMissionId);
        Assert.Empty(saved.ActiveMissionStates);
    }

    [Fact]
    public async Task ProgressWithoutDisconnect_IsPersistedAndRestored()
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        _service.UpdateObjectiveProgress(_player, 90001, 2, 2, 5);
        await Restart();
        Assert.Equal(1u, _service.GetPlayerMission(1001, 90001).CurrentStageOrder);
        Assert.Equal(2u, _service.GetPlayerMission(1001, 90001).Objectives[2].CurrentCount);
    }

    [Fact]
    public async Task SecondaryMission_ProgressRestoresAlongsidePrimary_AndAbortRemovesIt()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>
        { [90001] = new() { Id = 90001 }, [90002] = new() { Id = 90002 } });
        var first = SDBInterface.GetMissionObjectives(90001).ToList();
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        { [90001] = first, [90002] = [new() { MissionId = 90002, Order = 0, Name = "Kill 5 Chosen" }] });
        _service.ActivateMission(_player, 90001);
        _service.ActivateSecondaryMission(_player, 90002);
        _service.UpdateObjectiveProgress(_player, 90002, 1, 2, 5);
        await Restart();
        Assert.Equal(90001u, _player.CharacterEntity.ActiveMissionId);
        Assert.Equal(2u, _service.GetPlayerMission(1001, 90002).Objectives[1].CurrentCount);
        _service.AbortMission(_player, 90002);
        await Restart();
        Assert.DoesNotContain(_service.GetPlayerMissions(1001), m => m.MissionId == 90002);
    }

    [Theory]
    [InlineData("all_complete")]
    [InlineData("future_active")]
    [InlineData("zero_target")]
    [InlineData("duplicate_index")]
    [InlineData("null_objective")]
    public async Task MalformedCheckpoint_IsRejectedWithoutReplayingRewards(string corruption)
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        await Drain();
        var saved = LocalCharacterPersistence.LoadCharacter(2002)!;
        var checkpoint = Assert.Single(saved.ActiveMissionStates);
        switch (corruption)
        {
            case "all_complete":
                foreach (var obj in checkpoint.Objectives) { obj.Status = 2; obj.CurrentCount = obj.TargetCount; }
                break;
            case "future_active": checkpoint.Objectives[3].Status = 1; break;
            case "zero_target": checkpoint.Objectives[1].TargetCount = 0; break;
            case "duplicate_index": checkpoint.Objectives[1].ObjectiveIdx = 1; break;
            case "null_objective": checkpoint.Objectives[1] = null!; break;
        }
        File.WriteAllText(_path, JsonSerializer.Serialize(new[] { saved }));
        await Restart();
        Assert.Equal(0u, _service.GetPlayerMission(1001, 90001).CurrentStageOrder);
        Assert.DoesNotContain(90001u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public async Task ZoneTransferDisconnect_DoesNotEraseExportedCheckpoint()
    {
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        _service.UpdateObjectiveProgress(_player, 90001, 2, 3, 5);
        var transferred = _service.ExportPlayerState(1001);
        _shard.MigrateOut(_player);
        await Restart();
        Assert.Equal(3u, _service.GetPlayerMission(1001, 90001).Objectives[2].CurrentCount);
        Assert.NotNull(transferred);
    }

    [Fact]
    public async Task RestoredObjectiveTitle_UsesRawSdbVariablesAndCurrentCounters()
    {
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [90001] = [new() { MissionId = 90001, Order = 0, Name = "Kill {100}/{37527} Chosen" },
                       new() { MissionId = 90001, Order = 1, Name = "Return to officer" }]
        });
        _service.ActivateMission(_player, 90001);
        _service.UpdateObjectiveProgress(_player, 90001, 1, 2, 3);
        await Restart();
        var obj = _service.GetPlayerMission(1001, 90001).Objectives[1];
        Assert.Equal("Kill 2/3 Chosen", obj.Title);
        Assert.Equal("2/3", obj.ProgressText);
    }

    [Fact]
    public async Task ExplicitNullCheckpointCollections_InLegacySave_DoNotCrashLogin()
    {
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Legacy QA\",\"ActiveMissionId\":90001,\"ActiveMissionStates\":null,\"CompletedMissions\":null}]");
        await Restart();
        Assert.Equal(0u, _service.GetPlayerMission(1001, 90001).CurrentStageOrder);
    }

    [Fact]
    public async Task ReconnectIntoShardWithAnotherActiveMission_StillRestoresTheSavedInstanceMission()
    {
        // Round 25 (dungeon.matrix RECONNECT 815/3): the story mission had migrated to its instance shard; the client
        // reconnected into the open-world shard, which still held the golden-path mission in memory, and the story
        // mission was never read back from disk.
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [90001] = new() { Id = 90001 }, [90002] = new() { Id = 90002 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [90001] = [new() { MissionId = 90001, Order = 0, Name = "Reach terminal" },
                       new() { MissionId = 90001, Order = 1, Name = "Kill 5 Chosen" },
                       new() { MissionId = 90001, Order = 2, Name = "Return to officer" }],
            [90002] = [new() { MissionId = 90002, Order = 0, Name = "Explore the region" },
                       new() { MissionId = 90002, Order = 1, Name = "Report back" }],
        });
        _service.ActivateMission(_player, 90002);
        _service.ActivateMission(_player, 90001);
        _service.CompleteObjective(_player, 90001, 1);
        await Drain();
        var durable = File.ReadAllText(_path);
        Assert.Contains("90001", durable);

        // Open-world shard: only the golden-path mission is in memory.
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        _service.ActivateMission(_player, 90002);
        await Drain();
        File.WriteAllText(_path, durable); // the instance shard wrote last
        _player.CharacterEntity.ActiveMissionId = 90002;

        _service.InitializePlayerMissions(_player);

        var restored = _service.GetPlayerMission(1001, 90001);
        Assert.NotNull(restored);
        Assert.Equal((byte)2, restored.Status);
        Assert.Equal(1u, restored.CurrentStageOrder);
        Assert.NotNull(_service.GetPlayerMission(1001, 90002));
    }

    [Theory]
    [InlineData((byte)2, true)]   // repeatable story instance being replayed: progress kept
    [InlineData((byte)1, false)]  // one-time mission already completed: stale checkpoint ignored
    public async Task ReconnectRestoresAReplayedCompletedMissionOnlyWhenRepeatable(byte frequency, bool restored)
    {
        // Round 26 (BUG-0140): veterans replaying 497/506/815 lost the replay on every reconnect.
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [90003] = new() { Id = 90003, Frequency = frequency } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [90003] = [new() { MissionId = 90003, Order = 0, Name = "Enter the facility" },
                       new() { MissionId = 90003, Order = 1, Name = "Kill 5 Chosen" },
                       new() { MissionId = 90003, Order = 2, Name = "Return to officer" }],
        });
        _player.CharacterEntity.CompletedMissions.Add(90003);
        _service.ActivateMission(_player, 90003);
        _service.CompleteObjective(_player, 90003, 1);
        await Drain();
        var durable = File.ReadAllText(_path);

        _service = new MissionService(_shard, _shard.EventBus); // reconnect into a fresh shard
        _shard.Missions = _service;
        File.WriteAllText(_path, durable);
        _service.InitializePlayerMissions(_player);

        var state = _service.GetPlayerMission(1001, 90003);
        Assert.Equal(restored, state is { Status: 2, CurrentStageOrder: 1 });
    }

    public void Dispose()
    {
        Drain().GetAwaiter().GetResult();
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        _guard.Dispose();
        File.Delete(_path);
        File.Delete(_path + ".tmp");
    }
}

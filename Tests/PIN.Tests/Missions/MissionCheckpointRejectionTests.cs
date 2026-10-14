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
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public sealed class MissionCheckpointRejectionTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "mission-checkpoint-rejection-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly FakeShard _shard = new();
    private readonly TestPlayer _player;
    private MissionService _service;

    public MissionCheckpointRejectionTests()
    {
        Assert.True(AuditSdb.Available, "These regression cases require the exact prod-1962 client SDB.");
        _ = AuditSdb.Raw;
        var missions = new Dictionary<uint, Mission>
        {
            [505] = SDBInterface.GetMission(505), [508] = SDBInterface.GetMission(508),
        };
        var objectives = missions.Keys.ToDictionary(id => id, id => SDBInterface.GetMissionObjectives(id).ToList());
        SDBInterface.SetMissionsForTesting(missions);
        SDBInterface.SetMissionObjectivesForTesting(objectives);
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Checkpoint rejection QA\",\"ActiveMissionId\":0}]");
        _player = new TestPlayer(_shard) { PlayerId = 1001, CharacterId = 2002 };
        _shard.Clients[_player.SocketId] = _player;
        var character = new CharacterEntity(_shard, 2002);
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        var controller = new MissionAndMarkerController();
        controller.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
    }

    private async Task Restart()
    {
        Assert.True(await LocalCharacterPersistence.FlushMissionWritesAsync(2002));
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        _service.InitializePlayerMissions(_player);
    }

    [Theory]
    [InlineData(505u, "version")]
    [InlineData(508u, "version")]
    [InlineData(505u, "schema")]
    [InlineData(508u, "schema")]
    [InlineData(505u, "all_complete")]
    [InlineData(508u, "all_complete")]
    [InlineData(505u, "null_objective")]
    [InlineData(508u, "null_objective")]
    [InlineData(505u, "changed_content")]
    [InlineData(508u, "changed_content")]
    public async Task RejectedCheckpoint_RunsNormalInitialInternalObjective(uint missionId, string corruption)
    {
        _service.ActivateMission(_player, missionId);
        Assert.Equal(1u, _service.GetPlayerMission(1001, missionId).CurrentStageOrder);
        Assert.True(await LocalCharacterPersistence.FlushMissionWritesAsync(2002));
        var saved = LocalCharacterPersistence.LoadCharacter(2002)!;
        var checkpoint = Assert.Single(saved.ActiveMissionStates);
        switch (corruption)
        {
            case "version": checkpoint.Version = 99; break;
            case "schema": checkpoint.SchemaFingerprint = "incompatible"; break;
            case "all_complete":
                foreach (var obj in checkpoint.Objectives) { obj.Status = 2; obj.CurrentCount = obj.TargetCount; }
                break;
            case "null_objective": checkpoint.Objectives[0] = null!; break;
            case "changed_content":
                var definitions = new[] { 505u, 508u }.ToDictionary(id => id, id => SDBInterface.GetMissionObjectives(id).ToList());
                // Change the current SDB schema, preserving its internal delay semantics.
                var initial = definitions[missionId][0];
                definitions[missionId][0] = initial with { Name = initial.Name + " (updated)" };
                Assert.True(MissionService.IsInternalScriptObjective(new ObjectiveProgress
                {
                    Title = definitions[missionId][0].Name, Description = initial.Description,
                    WaypointId = initial.WaypointId, HasUiPopup = initial.HasUiPopup,
                }, _player));
                SDBInterface.SetMissionObjectivesForTesting(definitions);
                break;
        }
        File.WriteAllText(_path, JsonSerializer.Serialize(new[] { saved }));
        await Restart();
        var state = _service.GetPlayerMission(1001, missionId);
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Equal((byte)1, state.Objectives[2].Status);
        Assert.DoesNotContain(missionId, _player.CharacterEntity.CompletedMissions);
        Assert.True(await LocalCharacterPersistence.FlushMissionWritesAsync(2002));
        Assert.Equal(1u, Assert.Single(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates).CurrentStageOrder);
    }

    [Theory]
    [InlineData(505u)]
    [InlineData(508u)]
    public async Task ValidCheckpoint_DoesNotAdvanceAnInternalObjectiveAgain(uint missionId)
    {
        _service.ActivateMission(_player, missionId);
        Assert.True(await LocalCharacterPersistence.FlushMissionWritesAsync(2002));
        var saved = LocalCharacterPersistence.LoadCharacter(2002)!;
        var checkpoint = Assert.Single(saved.ActiveMissionStates);
        // A valid, partially started initial script step must remain a checkpoint,
        // rather than execute normal activation and potentially grant completion rewards.
        checkpoint.CurrentStageOrder = 0;
        foreach (var obj in checkpoint.Objectives)
        {
            obj.CurrentCount = 0;
            obj.Status = (byte)(obj.Order == 0 ? 1 : 0);
        }
        File.WriteAllText(_path, JsonSerializer.Serialize(new[] { saved }));
        await Restart();
        var state = _service.GetPlayerMission(1001, missionId);
        Assert.Equal(0u, state.CurrentStageOrder);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal((byte)0, state.Objectives[2].Status);
        Assert.DoesNotContain(missionId, _player.CharacterEntity.CompletedMissions);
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

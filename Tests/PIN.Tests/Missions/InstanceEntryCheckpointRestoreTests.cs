using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.Missions;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Actual entry-before-initialization order; component checkpoints, not authored playthroughs.</summary>
[Collection("StaticDB")]
public sealed class InstanceEntryCheckpointRestoreTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "instance-entry-checkpoint-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly List<FakeShard> _sessions = [];
    private readonly Dictionary<uint, List<MissionObjective>> _definitions;
    private FakeShard _shard = null!;
    private TestPlayer _player = null!;
    private MissionService _service = null!;

    public InstanceEntryCheckpointRestoreTests()
    {
        DataUtils.Init();
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        const string corpus = "research/testing/runs/release-readiness-20261011/mission-objectives.json";
        while (root != null && !File.Exists(Path.Combine(root.FullName, corpus)))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root!.FullName, corpus)));
        _definitions = doc.RootElement.EnumerateArray().Where(row => MissionService.MissionToZoneMap.ContainsKey(row.GetProperty("mission_id").GetUInt32()))
            .GroupBy(row => row.GetProperty("mission_id").GetUInt32()).ToDictionary(group => group.Key,
                group => group.OrderBy(row => row.GetProperty("order").GetUInt32()).ThenBy(row => row.GetProperty("row_ordinal").GetUInt32())
                    .Select(row => new MissionObjective
                    {
                        MissionId = group.Key, Order = row.GetProperty("order").GetUInt32(), WaypointId = row.GetProperty("waypoint_id").GetUInt32(),
                        Name = row.GetProperty("name").GetString()!.TrimEnd('\0'), Description = row.GetProperty("description").GetString()!.TrimEnd('\0'),
                        HasUiPopup = row.GetProperty("has_ui_popup").GetByte()
                    }).ToList());
        SDBInterface.SetMissionsForTesting(_definitions.Keys.ToDictionary(id => id, id => new Mission { Id = id, Frequency = 1 }));
        SDBInterface.SetMissionObjectivesForTesting(_definitions);
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Instance entry checkpoint QA\"}]");
    }

    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void FreshInstanceEntryBeforeInitializationPreservesGenuineTrustedVictoryAndConsumesReturnOnce(uint mission, uint zone)
    {
        var state = SeedAt(mission, zone, 3);
        TrustedWin(mission);
        string expected = Digest(state);
        Drain();
        string durableBefore = DurableDigest();
        Session(zone);
        string rewards = Rewards();
        _player.EnterZone(DataUtils.GetZone(zone));
        Drain();
        Assert.Equal(durableBefore, DurableDigest()); // No premature replacement write.
        Assert.Null(_service.GetPlayerMission(1001, mission));
        Assert.Equal(rewards, Rewards());
        _service.InitializePlayerMissions(_player);
        var restored = _service.GetPlayerMission(1001, mission);
        Assert.Equal(expected, Digest(restored));
        Assert.True(restored.InstanceEncounterWon);
        Assert.Equal(1, restored.InstanceEncounterVictoryVersion);
        Assert.Equal(rewards, Rewards());
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
        Drain();
        Assert.Equal(durableBefore, DurableDigest());
        _player.EnterZone(DataUtils.GetZone(zone));
        _service.InitializePlayerMissions(_player);
        Drain();
        Assert.Equal(durableBefore, DurableDigest());
        Assert.Equal(rewards, Rewards());
        _shard.ZoneId = 448;
        _player.EnterZone(DataUtils.GetZone(448));
        Assert.DoesNotContain(mission, _player.CharacterEntity.CompletedMissions);
        _shard.EntityMan.SendEliteLevelsInitialization(_player, _player.CharacterEntity);
        _player.Ready();
        _service.OnPlayerReady(_player);
        string afterReturn = Rewards();
        _player.EnterZone(DataUtils.GetZone(448));
        Assert.Equal(afterReturn, Rewards());
        Assert.Single(_player.CharacterEntity.CompletedMissions, id => id == mission);
        Assert.False(restored.InstanceEncounterWon);
        Drain();
        Assert.Empty(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates);
    }

    [Theory]
    [InlineData(1100u)]
    [InlineData(1104u)]
    [InlineData(1003u)]
    [InlineData(1102u)]
    [InlineData(1117u)]
    [InlineData(1113u)]
    [InlineData(1101u)]
    [InlineData(1134u)]
    [InlineData(1099u)]
    [InlineData(1106u)]
    [InlineData(1114u)]
    [InlineData(1155u)]
    [InlineData(1154u)]
    [InlineData(1008u)]
    [InlineData(803u)]
    [InlineData(864u)]
    [InlineData(1151u)]
    [InlineData(1007u)]
    [InlineData(1171u)]
    [InlineData(833u)]
    [InlineData(1181u)]
    [InlineData(1069u)]
    [InlineData(1093u)]
    public void EveryMappedInstanceFreshEntryPreservesExactAuthoredObjectiveCheckpoint(uint zone)
    {
        uint mission = MissionService.ZoneToMissionMap[zone];
        uint stage = _definitions[mission].Max(row => row.Order);
        var state = SeedAt(mission, zone, stage);
        uint row = state.Objectives.Values.First(objective => objective.Status == 1).ObjectiveIdx;
        Assert.True(_service.UpdateObjectiveProgress(_player, mission, row, 2, 5)); // Controlled partial script counter, no retail count claim.
        string expected = Digest(state);
        Drain();
        string durable = DurableDigest();
        Session(zone);
        _player.EnterZone(DataUtils.GetZone(zone));
        Drain();
        Assert.Equal(durable, DurableDigest());
        _service.InitializePlayerMissions(_player);
        Assert.Equal(expected, Digest(_service.GetPlayerMission(1001, mission)));
        Assert.Equal(0ul, _player.CharacterEntity!.ProgressionXp);
        Drain();
        Assert.Equal(durable, DurableDigest());
    }

    [Fact]
    public void PartialAgrievanCoreCounterAndUnrelatedPrimarySecondaryAndCompletedIdsSurviveFreshEntry()
    {
        var state = SeedAt(862, 803, 9);
        Assert.True(_service.UpdateObjectiveProgress(_player, 862, 10, 2, 3));
        Assert.True(_service.ActivateMission(_player, 815));
        Assert.True(_service.ActivateSecondaryMission(_player, 850));
        _player.CharacterEntity!.CompletedMissions.Add(495);
        _shard.MigrateOut(_player);
        Drain();
        string expected = Digest(state), durable = DurableDigest();
        Session(803);
        _player.EnterZone(DataUtils.GetZone(803));
        _service.InitializePlayerMissions(_player);
        Assert.Equal(expected, Digest(_service.GetPlayerMission(1001, 862)));
        Assert.Equal(815u, _player.CharacterEntity!.ActiveMissionId);
        Assert.Equal(new uint[] { 815, 850, 862 }, _service.GetPlayerMissions(1001).Where(m => m.Status == 2).Select(m => m.MissionId).OrderBy(id => id));
        Assert.Contains(495u, _player.CharacterEntity.CompletedMissions);
        Assert.Equal(0ul, _player.CharacterEntity.ProgressionXp);
        Drain();
        Assert.Equal(durable, DurableDigest());
    }

    [Fact]
    public void ActualEntryAppliesOnlyCurrentBoundTransportSnapshotAfterRestore()
    {
        SeedAt(862, 803, 2);
        Drain();
        Session(803);
        _player.EnterZone(DataUtils.GetZone(803));
        _service.InitializePlayerMissions(_player);
        var restored = _service.GetPlayerMission(1001, 862);
        Assert.Equal(3u, restored.CurrentStageOrder);
        Assert.Equal((byte)1, restored.Objectives[4].Status);
        Assert.All(restored.Objectives.Values.Where(row => row.Order > 3), row => Assert.Equal((byte)0, row.Status));
        _player.EnterZone(DataUtils.GetZone(803));
        Assert.Equal(3u, restored.CurrentStageOrder);
        Assert.Equal(0ul, _player.CharacterEntity!.ProgressionXp);
    }

    [Fact]
    public void AlreadyImportedNewerProgressWinsOverOlderDurableCheckpoint()
    {
        var state = SeedAt(862, 803, 9);
        Assert.True(_service.UpdateObjectiveProgress(_player, 862, 10, 1, 3));
        Drain();
        string older = DurableDigest();
        // Exported live state is newer than the durable writer. Test transfer precedence without forging victory.
        state.Objectives[10].CurrentCount = 2;
        state.Objectives[10].Percentage = 2f / 3f;
        var imported = _service.ExportPlayerState(1001);
        Session(803);
        _service.ImportPlayerState(1001, imported);
        _player.EnterZone(DataUtils.GetZone(803));
        _service.InitializePlayerMissions(_player);
        Assert.Same(state, _service.GetPlayerMission(1001, 862));
        Assert.Equal(2u, state.Objectives[10].CurrentCount);
        Assert.Equal(older, DurableDigest()); // Neither an old disk reload nor a progress write occurred.
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("service")]
    [InlineData("zone")]
    [InlineData("assigned")]
    [InlineData("body")]
    [InlineData("missing_body")]
    public void WrongOwnedArrivalCannotActivateMutateOrReplaceDurableState(string mismatch)
    {
        SeedAt(862, 803, 9);
        Drain();
        string durable = DurableDigest();
        Session(803);
        Invalidate(mismatch);
        _service.OnPlayerEnteredZone(_player, 803);
        Drain();
        Assert.Empty(_service.GetPlayerMissions(1001));
        Assert.Equal(durable, DurableDigest());
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("service")]
    [InlineData("zone")]
    [InlineData("assigned")]
    [InlineData("body")]
    public void RecordedFreshEntryRevalidatesOwnerBeforeApplyingTransport(string mismatch)
    {
        SeedAt(862, 803, 2);
        Drain();
        Session(803);
        _player.EnterZone(DataUtils.GetZone(803));
        Invalidate(mismatch);
        string durable = File.ReadAllText(_path);
        _service.InitializePlayerMissions(_player);
        if (mismatch == "zone")
        {
            Assert.Equal(2u, _service.GetPlayerMission(1001, 862).CurrentStageOrder);
        }
        else
        {
            Assert.Empty(_service.GetPlayerMissions(1001));
            Drain();
            Assert.Equal(durable, File.ReadAllText(_path));
        }
        Assert.DoesNotContain(862u, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    [InlineData(-1)]
    public void UnverifiedDurableProofRemainsRejectedAtFreshInstanceEntry(int version)
    {
        SeedAt(506, 1008, 3);
        Drain();
        var json = JsonNode.Parse(File.ReadAllText(_path))!.AsArray();
        var checkpoint = json[0]!["ActiveMissionStates"]![0]!.AsObject();
        checkpoint["InstanceEncounterWon"] = true;
        checkpoint["InstanceEncounterVictoryVersion"] = version;
        File.WriteAllText(_path, json.ToJsonString());
        Session(1008);
        _player.EnterZone(DataUtils.GetZone(1008));
        _service.InitializePlayerMissions(_player);
        var state = _service.GetPlayerMission(1001, 506);
        Assert.Equal(3u, state.CurrentStageOrder);
        Assert.False(state.InstanceEncounterWon);
        Assert.Equal(0, state.InstanceEncounterVictoryVersion);
        Assert.Equal(0ul, _player.CharacterEntity!.ProgressionXp);
    }

    [Fact]
    public void CompletedMappedMissionIsNotReactivatedAfterDurableRestore()
    {
        SeedAt(862, 803, 9);
        Assert.True(_service.CompleteMission(_player, 862));
        Drain();
        Session(803);
        string before = Rewards();
        _player.EnterZone(DataUtils.GetZone(803));
        _service.InitializePlayerMissions(_player);
        Assert.Null(_service.GetPlayerMission(1001, 862));
        Assert.Contains(862u, _player.CharacterEntity!.CompletedMissions);
        Assert.Equal(before, Rewards());
        Drain();
        Assert.DoesNotContain(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates, state => state.MissionId == 862);
    }

    [Fact]
    public void OldSessionWriterDrainsBeforeFreshInstanceRestoration()
    {
        var state = SeedAt(862, 803, 9);
        for (uint i = 1; i < 80; i++)
        {
            Assert.True(_service.UpdateObjectiveProgress(_player, 862, 10, i, 100));
        }

        string expected = Digest(state);
        Session(803); // Deliberately do not drain the old writer first.
        _player.EnterZone(DataUtils.GetZone(803));
        _service.InitializePlayerMissions(_player);
        Assert.Equal(expected, Digest(_service.GetPlayerMission(1001, 862)));
        Drain();
        var saved = Assert.Single(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates);
        Assert.Equal(79u, saved.Objectives.Single(row => row.ObjectiveIdx == 10).CurrentCount);
    }

    [Fact]
    public void ImportedEmptyLiveStateDoesNotResurrectOlderDurableMission()
    {
        SeedAt(862, 803, 9);
        Drain();
        string older = DurableDigest();
        Session(803);
        _service.ImportPlayerState(1001, new System.Collections.Concurrent.ConcurrentDictionary<uint, PlayerMissionState>());
        _player.CharacterEntity!.CompletedMissions.Add(862);
        _player.EnterZone(DataUtils.GetZone(803));
        _service.InitializePlayerMissions(_player);
        Assert.Null(_service.GetPlayerMission(1001, 862));
        Assert.Contains(862u, _player.CharacterEntity.CompletedMissions);
        Assert.Equal(0ul, _player.CharacterEntity.ProgressionXp);
        Drain();
        // Import/initialization do not flush transferred live state; obsolete disk data must not win in memory.
        Assert.Equal(older, DurableDigest());
        _shard.MigrateOut(_player); // A genuine persistence boundary must durably replace the obsolete snapshot.
        Drain();
        var saved = LocalCharacterPersistence.LoadCharacter(2002)!;
        Assert.DoesNotContain(saved.ActiveMissionStates, state => state.MissionId == 862);
        Assert.Contains(862u, saved.CompletedMissions);
    }

    [Theory]
    [InlineData("export")]
    [InlineData("disconnect")]
    public void ExportOrDisconnectClearsUnconsumedFreshArrival(string boundary)
    {
        SeedAt(862, 803, 2);
        Drain();
        Session(803);
        _player.EnterZone(DataUtils.GetZone(803));
        if (boundary == "export")
        {
            _service.ExportPlayerState(1001);
        }
        else
        {
            _shard.MigrateOut(_player);
        }

        _service.InitializePlayerMissions(_player);
        Assert.Equal(2u, _service.GetPlayerMission(1001, 862).CurrentStageOrder);
        Assert.Equal(0ul, _player.CharacterEntity!.ProgressionXp);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("schema")]
    [InlineData("count")]
    [InlineData("stage")]
    [InlineData("all_complete")]
    public void FreshMappedEntryRejectsMalformedCheckpointWithoutGrantingDungeonRewards(string corruption)
    {
        SeedAt(862, 803, 9);
        Drain();
        var saved = LocalCharacterPersistence.LoadCharacter(2002)!;
        var checkpoint = Assert.Single(saved.ActiveMissionStates);
        switch (corruption)
        {
            case "version": checkpoint.Version = 99; break;
            case "schema": checkpoint.SchemaFingerprint = "incompatible"; break;
            case "count": checkpoint.Objectives[9].TargetCount = 0; break;
            case "stage": checkpoint.CurrentStageOrder = 10; break;
            case "all_complete":
                foreach (var row in checkpoint.Objectives)
                {
                    row.Status = 2;
                    row.CurrentCount = row.TargetCount;
                }

                break;
        }
        File.WriteAllText(_path, JsonSerializer.Serialize(new[] { saved }));
        Session(803);
        string rewards = Rewards();
        _player.EnterZone(DataUtils.GetZone(803));
        Assert.Equal(rewards, Rewards());
        _service.InitializePlayerMissions(_player);
        var state = _service.GetPlayerMission(1001, 862);
        Assert.Equal(0u, state.CurrentStageOrder);
        Assert.False(state.InstanceEncounterWon);
        Assert.DoesNotContain(862u, _player.CharacterEntity!.CompletedMissions);
        Assert.Equal(rewards, Rewards());
    }

    [Fact]
    public void MissingDurableProofFieldDoesNotInventVictoryAtFreshInstanceEntry()
    {
        SeedAt(506, 1008, 3);
        Drain();
        var json = JsonNode.Parse(File.ReadAllText(_path))!.AsArray();
        var checkpoint = json[0]!["ActiveMissionStates"]![0]!.AsObject();
        checkpoint["InstanceEncounterWon"] = true;
        checkpoint.Remove("InstanceEncounterVictoryVersion");
        File.WriteAllText(_path, json.ToJsonString());
        Session(1008);
        _player.EnterZone(DataUtils.GetZone(1008));
        _service.InitializePlayerMissions(_player);
        var state = _service.GetPlayerMission(1001, 506);
        Assert.False(state.InstanceEncounterWon);
        Assert.Equal(3u, state.CurrentStageOrder);
        Assert.Equal(0ul, _player.CharacterEntity!.ProgressionXp);
    }

    public void Dispose()
    {
        Drain();
        foreach (var shard in _sessions)
        {
            foreach (var encounter in shard.Encounters.Values.OfType<TitanBossEncounter>())
            {
                encounter.Dispose();
            }

            shard.Dispose();
        }
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        _guard.Dispose();
        // Keep isolated files because inventory persistence owns its .tmp independently.
    }

    private static string Digest(PlayerMissionState state) => string.Join("|", state.Objectives.Values.OrderBy(row => row.ObjectiveIdx)
        .Select(row => $"{row.ObjectiveIdx}:{row.Order}:{row.Status}:{row.CurrentCount}:{row.TargetCount}"));

    private void Session(uint zone)
    {
        _shard = new FakeShard { ZoneId = zone };
        _sessions.Add(_shard);
        _player = new TestPlayer(_shard) { PlayerId = 1001, CharacterId = 2002, CurrentZone = DataUtils.GetZone(zone) };
        var character = new CharacterEntity(_shard, 2002) { Position = new Vector3(100, 100, 10) };
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new CharacterInventory(_shard, _player, character);
        _shard.Clients[1001] = _player;
        _shard.Entities[2002] = character;
        var controller = new MissionAndMarkerController();
        controller.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
    }

    private void Drain() => Assert.True(LocalCharacterPersistence.FlushMissionWritesAsync(2002).GetAwaiter().GetResult());

    private string DurableDigest() => JsonSerializer.Serialize(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates.OrderBy(state => state.MissionId));

    private string Rewards() => $"{_player.CharacterEntity!.CurrentLevel}:{_player.CharacterEntity.ProgressionXp}:{_player.CharacterEntity.EliteXp}|" +
        string.Join("|", _player.Inventory.Items.Values.OrderBy(item => item.GUID).Select(item => $"I:{item.GUID}:{item.SdbId}")) +
        string.Join("|", _player.Inventory.Resources.OrderBy(item => item.Key).Select(item => $"R:{item.Key}:{item.Value.Quantity}"));

    private PlayerMissionState SeedAt(uint mission, uint zone, uint stage)
    {
        Session(zone);
        Assert.True(_service.ActivateMission(_player, mission));
        var state = _service.GetPlayerMission(1001, mission);
        while (state.CurrentStageOrder < stage)
        {
            var rows = state.Objectives.Values.Where(row => row.Status == 1 && row.Order == state.CurrentStageOrder).ToList();
            Assert.NotEmpty(rows);
            foreach (var row in rows)
            {
                Assert.True(_service.CompleteObjective(_player, mission, row.ObjectiveIdx));
            }
        }
        Assert.Equal(stage, state.CurrentStageOrder);
        return state;
    }

    private void TrustedWin(uint mission)
    {
        var config = TitanBossEncounter.GetDefaultConfig(mission == 506 ? TitanType.CryoMech : TitanType.OphanimOverseer)
            with { RewardXp = 0, RewardCrystite = 0, RewardAmp = 0 };
        var encounter = new TitanBossEncounter(_shard, _shard.GetNextGuid(), [_player], _player.CharacterEntity!.Position, config);
        _shard.Encounters[encounter.EntityId] = encounter;
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.True(_service.GetPlayerMission(1001, mission).InstanceEncounterWon);
    }

    private void Invalidate(string mismatch)
    {
        switch (mismatch)
        {
            case "removed": _shard.Clients.Remove(1001); break;
            case "replaced": _shard.Clients[1001] = new TestPlayer(_shard) { PlayerId = 1001, CharacterId = 2002 }; break;
            case "service": _shard.Missions = new MissionService(_shard, _shard.EventBus); break;
            case "zone": _player.CurrentZone = DataUtils.GetZone(448); break;
            case "assigned":
                var other = new FakeShard { ZoneId = 803 }; _sessions.Add(other); _player.AssignedShard = other; break;
            case "body":
                var otherBody = new FakeShard { ZoneId = 803 }; _sessions.Add(otherBody);
                _player.CharacterEntity = new CharacterEntity(otherBody, 2002); break;
            case "missing_body": _player.CharacterEntity = null; break;
        }
    }
}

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

/// <summary>Exact return-only rows and isolated durable saves; server components, not native traversal.</summary>
[Collection("StaticDB")]
public sealed class DungeonVictoryCheckpointAuthorityTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "dungeon-proof-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly List<FakeShard> _sessions = [];
    private FakeShard _shard = null!;
    private TestPlayer _player = null!;
    private MissionService _service = null!;

    public DungeonVictoryCheckpointAuthorityTests()
    {
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Dungeon checkpoint proof QA\"}]");
        DataUtils.Init();
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
    }

    private void CreateSession(uint zone)
    {
        _shard = new FakeShard { ZoneId = zone };
        _sessions.Add(_shard);
        _player = new TestPlayer(_shard)
        {
            PlayerId = 1001, CharacterId = 2002, CurrentZone = DataUtils.GetZone(zone)
        };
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

    private PlayerMissionState ArrangeReturn(uint mission, uint zone)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "research", "testing", "runs", "release-readiness-20261011", "mission-objectives.json")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        string corpus = Path.Combine(root!.FullName, "research", "testing", "runs", "release-readiness-20261011", "mission-objectives.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(corpus));
        var rows = doc.RootElement.EnumerateArray().Where(row => row.GetProperty("mission_id").GetUInt32() == mission)
            .OrderBy(row => row.GetProperty("order").GetUInt32()).ThenBy(row => row.GetProperty("row_ordinal").GetUInt32())
            .Select(row => new MissionObjective
            {
                MissionId = mission, Order = row.GetProperty("order").GetUInt32(),
                WaypointId = row.GetProperty("waypoint_id").GetUInt32(),
                Name = row.GetProperty("name").GetString()!.TrimEnd('\0'),
                Description = row.GetProperty("description").GetString()!.TrimEnd('\0'),
                HasUiPopup = row.GetProperty("has_ui_popup").GetByte()
            }).ToList();
        Assert.Equal(4, rows.Count);
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [mission] = new() { Id = mission } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [mission] = rows });
        CreateSession(zone);
        Assert.True(_service.ActivateMission(_player, mission));
        _service.OnPlayerEnteredZone(_player, zone);
        var state = _service.GetPlayerMission(1001, mission);
        Assert.Equal(3u, state.CurrentStageOrder);
        Assert.False(state.InstanceEncounterWon);
        return state;
    }

    private void Drain() => Assert.True(LocalCharacterPersistence.FlushMissionWritesAsync(2002).GetAwaiter().GetResult());

    private PlayerMissionState Restart(uint mission, uint zone)
    {
        Drain();
        CreateSession(zone); // New shard/player/service, rather than surviving old event subscriptions.
        _service.InitializePlayerMissions(_player);
        var restored = _service.GetPlayerMission(1001, mission);
        Assert.NotNull(restored);
        return restored;
    }

    private void Win(uint mission)
    {
        var type = mission == 506 ? TitanType.CryoMech : TitanType.OphanimOverseer;
        var config = TitanBossEncounter.GetDefaultConfig(type) with { RewardXp = 0, RewardCrystite = 0, RewardAmp = 0 };
        var encounter = new TitanBossEncounter(_shard, _shard.GetNextGuid(), [_player], _player.CharacterEntity!.Position, config);
        _shard.Encounters[encounter.EntityId] = encounter;
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
    }

    private static string Digest(PlayerMissionState state) => string.Join("|", state.Objectives.Values.OrderBy(row => row.ObjectiveIdx)
        .Select(row => $"{row.ObjectiveIdx}:{row.Order}:{row.Status}:{row.CurrentCount}:{row.TargetCount}"));

    [Theory]
    [InlineData(506u, 1008u, 0)]
    [InlineData(502u, 1007u, 0)]
    [InlineData(506u, 1008u, 99)]
    [InlineData(502u, 1007u, 99)]
    [InlineData(506u, 1008u, -1)]
    [InlineData(502u, 1007u, -1)]
    public void LegacyOrUnknownProofCannotAuthorizeReturnAndPreservesObjectiveProgress(uint mission, uint zone, int version)
    {
        var arranged = ArrangeReturn(mission, zone);
        string before = Digest(arranged);
        // Adversarial old schema: valid objective checkpoint with formerly permissive boolean victory.
        arranged.InstanceEncounterWon = true;
        arranged.InstanceEncounterVictoryVersion = version;
        _shard.MigrateOut(_player);
        Drain();
        // The new writer sanitizes invalid in-memory gates. Inject the actual legacy
        // durable shape after that writer has drained, so this tests restore itself.
        var legacyJson = JsonNode.Parse(File.ReadAllText(_path))!.AsArray();
        var legacyCheckpoint = legacyJson[0]!["ActiveMissionStates"]![0]!.AsObject();
        legacyCheckpoint["InstanceEncounterWon"] = true;
        legacyCheckpoint["InstanceEncounterVictoryVersion"] = version;
        File.WriteAllText(_path, legacyJson.ToJsonString());
        var restored = Restart(mission, zone);
        Assert.Equal(3u, restored.CurrentStageOrder);
        Assert.Equal(before, Digest(restored));
        Assert.False(restored.InstanceEncounterWon);
        Assert.Equal(0, restored.InstanceEncounterVictoryVersion);
        _player.CurrentZone = DataUtils.GetZone(448);
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(before, Digest(restored));
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void LegacySaveWithNoProofFieldClearsOnlyVictoryGate(uint mission, uint zone)
    {
        var arranged = ArrangeReturn(mission, zone);
        string before = Digest(arranged);
        arranged.InstanceEncounterWon = true;
        _shard.MigrateOut(_player);
        Drain();
        var json = JsonNode.Parse(File.ReadAllText(_path))!.AsArray();
        var checkpoint = json[0]!["ActiveMissionStates"]![0]!.AsObject();
        checkpoint["InstanceEncounterWon"] = true;
        checkpoint.Remove("InstanceEncounterVictoryVersion");
        File.WriteAllText(_path, json.ToJsonString());
        var restored = Restart(mission, zone);
        Assert.Equal(before, Digest(restored));
        Assert.False(restored.InstanceEncounterWon);
        Assert.Equal(0, restored.InstanceEncounterVictoryVersion);
        _player.CurrentZone = DataUtils.GetZone(448);
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(506u, 1008u, 0)]
    [InlineData(502u, 1007u, 0)]
    [InlineData(506u, 1008u, 99)]
    [InlineData(502u, 1007u, 99)]
    [InlineData(506u, 1008u, -1)]
    [InlineData(502u, 1007u, -1)]
    public void UnverifiedInMemoryVictoryCannotAuthorizeReturnWithoutRestart(uint mission, uint zone, int version)
    {
        var state = ArrangeReturn(mission, zone);
        string before = Digest(state);
        state.InstanceEncounterWon = true;
        state.InstanceEncounterVictoryVersion = version;
        _player.CurrentZone = DataUtils.GetZone(448);
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(before, Digest(state));
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void TrustedVictorySurvivesDurableRestoreSameInstanceReconnectThenReturnsExactlyOnce(uint mission, uint zone)
    {
        var arranged = ArrangeReturn(mission, zone);
        string before = Digest(arranged);
        Win(mission);
        Assert.True(arranged.InstanceEncounterWon);
        Assert.Equal(MissionService.CurrentInstanceEncounterVictoryVersion, arranged.InstanceEncounterVictoryVersion);
        Drain();
        var saved = Assert.Single(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates);
        Assert.True(saved.InstanceEncounterWon);
        Assert.Equal(MissionService.CurrentInstanceEncounterVictoryVersion, saved.InstanceEncounterVictoryVersion);
        var restored = Restart(mission, zone);
        Assert.Equal(before, Digest(restored));
        Assert.True(restored.InstanceEncounterWon);
        Assert.Equal(MissionService.CurrentInstanceEncounterVictoryVersion, restored.InstanceEncounterVictoryVersion);
        _service.OnPlayerEnteredZone(_player, zone); // Same-instance reconnect entry must not reset proof.
        Assert.True(restored.InstanceEncounterWon);
        Assert.Equal(before, Digest(restored));
        _player.CurrentZone = DataUtils.GetZone(448);
        _shard.ZoneId = 448;
        _service.OnPlayerEnteredZone(_player, 448);
        _service.OnPlayerEnteredZone(_player, 448);
        _shard.EntityMan.SendEliteLevelsInitialization(_player, _player.CharacterEntity!);
        _player.Ready();
        _service.OnPlayerReady(_player);
        Assert.Equal(1, _player.CharacterEntity!.CompletedMissions.Count(id => id == mission));
        Assert.False(restored.InstanceEncounterWon);
        Assert.Equal(0, restored.InstanceEncounterVictoryVersion);
        Drain();
        Assert.Empty(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates);
    }

    /// <summary>
    /// Round 26 (BUG-0140): the live return goes through ShardHost.Transfer - the instance shard exports the mission
    /// state, the New Eden shard imports it, then EnterZone and the client's Ready arrive on the new shard.
    /// </summary>
    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void VerifiedReturnIsCreditedAfterTheShardTransferBackToNewEden(uint mission, uint zone)
        => ReturnThroughTransfer(mission, zone, reconnectBeforeVictory: false);

    /// <summary>BUG-0140 live sequence: client restarted inside the instance before the boss, then the return.</summary>
    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void VerifiedReturnIsCreditedAfterAReconnectInsideTheInstance(uint mission, uint zone)
        => ReturnThroughTransfer(mission, zone, reconnectBeforeVictory: true);

    private void ReturnThroughTransfer(uint mission, uint zone, bool reconnectBeforeVictory)
    {
        var state = ArrangeReturn(mission, zone);
        if (reconnectBeforeVictory)
        {
            state = Restart(mission, zone);
            _service.OnPlayerEnteringZone(_player, zone);
            _service.OnPlayerEnteredZone(_player, zone);
            _shard.EntityMan.SendEliteLevelsInitialization(_player, _player.CharacterEntity!);
            _player.Ready();
            _service.OnPlayerReady(_player);
        }

        Win(mission);
        Assert.True(state.InstanceEncounterWon);
        var instance = _shard;
        var instanceService = _service;
        var player = _player;
        var character = player.CharacterEntity!;

        var hub = new FakeShard { ZoneId = 448 };
        _sessions.Add(hub);
        var hubService = new MissionService(hub, hub.EventBus);
        hub.Missions = hubService;

        // ShardHost.Transfer, in its order
        var exported = instanceService.ExportPlayerState(player.PlayerId);
        instance.Clients.Remove(1001);
        instance.Entities.Remove(2002);
        player.ReassignShard(hub);
        character.RehomeTo(hub);
        player.Inventory.Rehome(hub);
        hub.Clients[1001] = player;
        hub.Entities[2002] = character;
        hubService.ImportPlayerState(player.PlayerId, exported);

        // NetworkPlayer.EnterZone, then the client's Ready
        player.CurrentZone = DataUtils.GetZone(448);
        hubService.OnPlayerEnteringZone(player, 448);
        hubService.OnPlayerEnteredZone(player, 448);
        hub.EntityMan.SendEliteLevelsInitialization(player, character);
        player.Ready();
        hubService.OnPlayerReady(player);

        var after = hubService.GetPlayerMission(1001, mission);
        Assert.NotNull(after);
        Assert.Equal((byte)3, after.Status);
        Assert.Equal(1, character.CompletedMissions.Count(id => id == mission));
    }

    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void FreshLoginArrivalBeforeDurableRestoreConsumesVerifiedReturnExactlyOnce(uint mission, uint instanceZone)
    {
        ArrangeReturn(mission, instanceZone);
        Win(mission);
        Drain();
        CreateSession(448);
        // NetworkPlayer.EnterZone invokes the arrival hook before EnterZoneAck's
        // SendLoginPackets invokes InitializePlayerMissions. Do not reverse them.
        _player.EnterZone(DataUtils.GetZone(448));
        Assert.Null(_service.GetPlayerMission(1001, mission));
        _service.InitializePlayerMissions(_player);
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
        Assert.True(_service.GetPlayerMission(1001, mission).InstanceEncounterWon);
        _shard.EntityMan.SendEliteLevelsInitialization(_player, _player.CharacterEntity);
        _player.Ready();
        _service.OnPlayerReady(_player);
        Assert.Contains(mission, _player.CharacterEntity!.CompletedMissions);
        var completed = _service.GetPlayerMission(1001, mission);
        Assert.Equal(3, completed.Status);
        Assert.False(completed.InstanceEncounterWon);
        Assert.Equal(0, completed.InstanceEncounterVictoryVersion);
        var xp = _player.CharacterEntity.ProgressionXp;
        Assert.True(xp > 0); // ProgressionXp is the remainder after level costs are spent.
        var progression = (_player.CharacterEntity.CurrentLevel, xp, _player.CharacterEntity.EliteXp);
        string rewards = RewardDigest();
        Drain();
        _service.InitializePlayerMissions(_player);
        _player.EnterZone(DataUtils.GetZone(448));
        Assert.Equal(xp, _player.CharacterEntity.ProgressionXp);
        Assert.Equal(progression, (_player.CharacterEntity.CurrentLevel, _player.CharacterEntity.ProgressionXp, _player.CharacterEntity.EliteXp));
        Assert.Equal(rewards, RewardDigest());
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == mission));
        Drain();
        var durable = LocalCharacterPersistence.LoadCharacter(2002)!;
        Assert.Empty(durable.ActiveMissionStates);
        Assert.Single(durable.CompletedMissions.Where(id => id == mission));
    }

    [Theory]
    [InlineData(506u, 1008u, 0)]
    [InlineData(502u, 1007u, 0)]
    [InlineData(506u, 1008u, 99)]
    [InlineData(502u, 1007u, -1)]
    public void FreshLoginArrivalDoesNotPromoteUnverifiedDurableReturn(uint mission, uint instanceZone, int version)
    {
        ArrangeReturn(mission, instanceZone);
        Drain();
        var json = JsonNode.Parse(File.ReadAllText(_path))!.AsArray();
        var checkpoint = json[0]!["ActiveMissionStates"]![0]!.AsObject();
        checkpoint["InstanceEncounterWon"] = true;
        checkpoint["InstanceEncounterVictoryVersion"] = version;
        File.WriteAllText(_path, json.ToJsonString());
        CreateSession(448);
        _player.EnterZone(DataUtils.GetZone(448));
        _service.InitializePlayerMissions(_player);
        var restored = _service.GetPlayerMission(1001, mission);
        Assert.Equal(2, restored.Status);
        Assert.Equal(3u, restored.CurrentStageOrder);
        Assert.False(restored.InstanceEncounterWon);
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
        Assert.Equal(0ul, _player.CharacterEntity.ProgressionXp);
    }

    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void DurableRestoreWithoutArrivalDoesNotInventReturn(uint mission, uint instanceZone)
    {
        ArrangeReturn(mission, instanceZone);
        Win(mission);
        Drain();
        CreateSession(448);
        _service.InitializePlayerMissions(_player);
        var restored = _service.GetPlayerMission(1001, mission);
        Assert.Equal(2, restored.Status);
        Assert.True(restored.InstanceEncounterWon);
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void ArrivalToInstanceBeforeRestoreDoesNotConsumeVerifiedReturn(uint mission, uint instanceZone)
    {
        ArrangeReturn(mission, instanceZone);
        Win(mission);
        Drain();
        CreateSession(instanceZone);
        _player.EnterZone(DataUtils.GetZone(instanceZone));
        _service.InitializePlayerMissions(_player);
        var restored = _service.GetPlayerMission(1001, mission);
        Assert.Equal(2, restored.Status);
        Assert.Equal(3u, restored.CurrentStageOrder);
        // The separate instance-entry repair now restores this proof before mapped entry.
        Assert.True(restored.InstanceEncounterWon);
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
        Assert.Equal(0ul, _player.CharacterEntity.ProgressionXp);
    }

    private string RewardDigest() => string.Join("|", _player.Inventory.Items.Values.OrderBy(item => item.GUID).Select(item => $"I:{item.GUID}:{item.SdbId}")) +
        string.Join("|", _player.Inventory.Resources.OrderBy(item => item.Key).Select(item => $"R:{item.Key}:{item.Value.Quantity}"));

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("service")]
    [InlineData("zone")]
    [InlineData("shard")]
    public void RecordedArrivalCannotAuthorizeStalePlayerServiceOrDestination(string mismatch)
    {
        ArrangeReturn(506, 1008);
        Win(506);
        Drain();
        CreateSession(448);
        _player.EnterZone(DataUtils.GetZone(448));
        switch (mismatch)
        {
            case "removed": _shard.Clients.Remove(1001); break;
            case "replaced":
                var replacement = new TestPlayer(_shard) { PlayerId = 1001, CharacterId = 2002, CharacterEntity = _player.CharacterEntity,
                    CurrentZone = DataUtils.GetZone(448), Inventory = _player.Inventory };
                _shard.Clients[1001] = replacement;
                _player = replacement;
                break;
            case "service": _shard.Missions = new MissionService(_shard, _shard.EventBus); break;
            case "zone": _player.CurrentZone = DataUtils.GetZone(1030); break;
            case "shard":
                var other = new FakeShard { ZoneId = 448 };
                _sessions.Add(other);
                _player.AssignedShard = other;
                break;
        }

        string durableBefore = File.ReadAllText(_path);
        _service.InitializePlayerMissions(_player);
        var restored = _service.GetPlayerMission(1001, 506);
        if (mismatch is "removed" or "service" or "shard")
        {
            Assert.Null(restored);
            Drain();
            Assert.Equal(durableBefore, File.ReadAllText(_path));
            Assert.True(Assert.Single(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates).InstanceEncounterWon);
        }
        else
        {
            Assert.Equal(2, restored.Status);
            Assert.True(restored.InstanceEncounterWon);
        }
        Assert.DoesNotContain(506u, _player.CharacterEntity!.CompletedMissions);
        Assert.Equal(0ul, _player.CharacterEntity.ProgressionXp);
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
        // Retain this isolated save to avoid racing an inventory-owned .tmp.
    }
}

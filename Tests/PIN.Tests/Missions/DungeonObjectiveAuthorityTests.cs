using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>
/// Exact prod-1962 objective rows from the recorded SDB extraction, not the old three-row
/// synthetic dungeon fixture. Selecting an active stage is test arrangement, not evidence
/// that the player traversed earlier gates. Configured boss names remain reconstruction.
/// </summary>
[Collection("StaticDB")]
public sealed class DungeonObjectiveAuthorityTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "dungeon-authority-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly MissionService _service;

    public DungeonObjectiveAuthorityTests()
    {
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Dungeon authority QA\"}]");
        _shard = new FakeShard();
        _player = new TestPlayer(_shard) { PlayerId = 1001, CharacterId = 2002 };
        var character = new CharacterEntity(_shard, 2002);
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new CharacterInventory(_shard, _player, character);
        _shard.Clients[1001] = _player;
        var controller = new MissionAndMarkerController();
        controller.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
    }

    [Theory]
    [InlineData(3u)]
    [InlineData(15u)]
    [InlineData(16u)]
    [InlineData(17u)]
    [InlineData(18u)]
    [InlineData(19u)]
    [InlineData(21u)]
    public void Exact838_ConfiguredHarbingerCannotReplaceDoorGiGiBathshebaOgrixOrDebris(uint order)
    {
        var state = ArrangeExactStage(838, 1114, order);
        var before = ObjectiveDigest(state);
        var encounter = Win(1114);
        encounter.OnSuccess();
        Assert.Equal(before, ObjectiveDigest(state));
        Assert.Equal(order, state.CurrentStageOrder);
        Assert.DoesNotContain(838u, _player.CharacterEntity!.CompletedMissions);
    }

    [Fact]
    public void Exact838_OgrixVictoryCompletesKillBossStage()
    {
        // Round 22l: the M11 instance boss is Ogrix 2272; its verified victory completes only row 20 "Kill Boss".
        var state = ArrangeExactStage(838, 1114, 20);
        var encounter = Win(1114);
        encounter.OnSuccess();
        Assert.Equal(21u, state.CurrentStageOrder);
    }

    [Fact]
    public void Exact836_ExecutionerVictoryCompletesKillExecutionerStage()
    {
        // Round 22l: the M09 instance boss is the Executioner 2332; its verified victory completes row 11 only.
        var state = ArrangeExactStage(836, 1099, 11);
        Win(1099);
        Assert.Equal(12u, state.CurrentStageOrder);
    }

    [Theory]
    [InlineData(12u)]
    [InlineData(13u)]
    public void Exact836_ConfiguredExtractionOverseerCannotReplaceExecutionerOrKaraActions(uint order)
    {
        // Config zone1099 uses Chosen Extraction Overseer, not the SDB Executioner.
        var state = ArrangeExactStage(836, 1099, order);
        var before = ObjectiveDigest(state);
        Win(1099);
        Assert.Equal(before, ObjectiveDigest(state));
        Assert.DoesNotContain(836u, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(4u)]
    [InlineData(5u)]
    [InlineData(7u)]
    [InlineData(8u)]
    [InlineData(9u)]
    [InlineData(10u)]
    [InlineData(11u)]
    [InlineData(13u)]
    [InlineData(14u)]
    [InlineData(16u)]
    [InlineData(17u)]
    public void Exact862_AgrievanVictoryCannotCompleteDetonatorCoreOrRallyAction(uint order)
    {
        var state = ArrangeExactStage(862, 803, order);
        var before = ObjectiveDigest(state);
        Win(803);
        Assert.Equal(before, ObjectiveDigest(state));
        Assert.Equal(order, state.CurrentStageOrder);
        Assert.DoesNotContain(862u, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(12u)]
    [InlineData(15u)]
    [InlineData(18u)]
    public void Exact862_IntermediateCaveEscapeIsNotAnOpenWorldReturn(uint order)
    {
        var state = ArrangeExactStage(862, 803, order);
        state.InstanceEncounterWon = true; // Adversarial stale/persisted victory; not a real win.
        var before = ObjectiveDigest(state);
        _player.CurrentZone = DataUtils.GetZone(448);
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(before, ObjectiveDigest(state));
        Assert.Equal(order, state.CurrentStageOrder);
    }

    [Theory]
    [InlineData(838u, 1114u, 20u)]
    [InlineData(838u, 1114u, 21u)]
    [InlineData(836u, 1099u, 11u)]
    [InlineData(862u, 803u, 19u)]
    public void ExactNamedBossAndDebrisRows_RejectUnrelatedAttributedNpcDeath(uint mission, uint zone, uint order)
    {
        var state = ArrangeExactStage(mission, zone, order);
        var before = ObjectiveDigest(state);
        var victim = new CharacterEntity(_shard, 9001) { TypeId = 42, LastAttacker = _player.CharacterEntity };
        _shard.EventBus.Publish(new CharacterDiedEvent(victim));
        Assert.Equal(before, ObjectiveDigest(state));
        Assert.DoesNotContain(mission, _player.CharacterEntity!.CompletedMissions);
    }

    [Fact]
    public void Exact862_FinalAgrievanVictoryCompletesOnlyWhenItsRowIsActive_AndDuplicateIsHarmless()
    {
        var state = ArrangeExactStage(862, 803, 19);
        var encounter = Win(803);
        Assert.Equal((byte)3, state.Status);
        Assert.Contains(862u, _player.CharacterEntity!.CompletedMissions);
        var after = ObjectiveDigest(state);
        encounter.OnSuccess();
        Assert.Equal(after, ObjectiveDigest(state));
        Assert.Equal(1, _player.CharacterEntity.CompletedMissions.Count(x => x == 862));
    }

    [Theory]
    [InlineData(1010u, 1171u, 4u, "Serkan")]
    [InlineData(507u, 833u, 3u, "Necronus")]
    [InlineData(1045u, 1181u, 3u, "Septix")]
    [InlineData(863u, 1151u, 3u, "Aliyan & Tarantus Boss Duo")]
    public void ExactCoarseVictoryWrappers_ExplicitReconstructionCompatibility(uint mission, uint zone, uint order, string boss)
    {
        // Wrapper acceptance is reconstruction compatibility; not certification of its internal mechanics.
        var state = ArrangeExactStage(mission, zone, order);
        Assert.Equal(boss, ConfigFor(zone).BossName);
        Win(zone);
        Assert.Equal((byte)3, state.Status);
        Assert.Contains(mission, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(506u, 1008u, "Cryo-Mech Destroyer")]
    [InlineData(502u, 1007u, "Ophanim Overseer")]
    public void ExactReturnOnlyMissions_RequireWinThenReturn_AndCompleteOnce(uint mission, uint zone, string boss)
    {
        // Exact SDB sequences have no in-instance boss row. Arrange return3 after prior gates.
        var state = ArrangeExactStage(mission, zone, 3);
        _player.CurrentZone = DataUtils.GetZone(448);
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
        _player.CurrentZone = DataUtils.GetZone(zone);
        Assert.Equal(boss, ConfigFor(zone).BossName);
        Win(zone);
        Assert.Equal((byte)2, state.Status);
        Assert.True(state.InstanceEncounterWon);
        _player.CurrentZone = DataUtils.GetZone(448);
        _shard.ZoneId = 448;
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal((byte)3, state.Status);
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(1, _player.CharacterEntity!.CompletedMissions.Count(x => x == mission));
    }

    [Fact]
    public void Exact862_WrongMappedZoneVictoryDoesNotCreditMission()
    {
        var state = ArrangeExactStage(862, 803, 19);
        _service.OnInstanceEncounterWon(_player, 1114, "Agrievan");
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
    }

    [Fact]
    public void Exact862_PlayerOutsideInstanceCannotReceiveItsVictory()
    {
        var state = ArrangeExactStage(862, 803, 19);
        _player.CurrentZone = DataUtils.GetZone(448);
        Win(803);
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
    }

    [Fact]
    public void Exact862_CallbackFromAnotherShardZoneCannotReceiveItsVictory()
    {
        var state = ArrangeExactStage(862, 803, 19);
        _shard.ZoneId = 1114;
        _service.OnInstanceEncounterWon(_player, 803, "Agrievan");
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
    }

    [Fact]
    public void Exact862_LegacyStringNameWithoutEncounterAuthorityCannotCreditVictory()
    {
        var state = ArrangeExactStage(862, 803, 19);
        _service.OnInstanceEncounterWon(_player, 803, "Agrievan");
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
    }

    [Fact]
    public void Exact862_WrongBossCallbackCannotCreditAgrievan()
    {
        var state = ArrangeExactStage(862, 803, 19);
        _service.OnInstanceEncounterWon(_player, 803, "Chosen Harbinger");
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
    }

    [Theory]
    [InlineData("healthy")]
    [InlineData("despawned")]
    [InlineData("missing")]
    [InlineData("failed")]
    [InlineData("nonparticipant-off-mission")]
    [InlineData("not-rostered")]
    public void AuthoritativeEncounter_RejectsNonVictoryAndIneligibleParticipant(string invalidity)
    {
        var state = ArrangeExactStage(862, 803, 19);
        if (invalidity == "missing") _shard.EntityMan = null!;
        var encounter = new TitanBossEncounter(_shard, 771101, invalidity == "nonparticipant-off-mission" ? [] : [_player],
            _player.CharacterEntity!.Position, ConfigFor(803));
        _shard.Encounters[encounter.EntityId] = encounter;
        if (invalidity == "nonparticipant-off-mission") state.Status = 4; // Round 28: only players on the instance's mission join late
        if (invalidity is "nonparticipant-off-mission" or "not-rostered" or "failed") encounter.BossEntity!.SetCurrentHealth(0);
        if (invalidity == "despawned") _shard.Entities.Remove(encounter.BossEntity!.EntityId);
        if (invalidity == "not-rostered") _shard.Clients.Remove(1001);
        if (invalidity == "failed") encounter.OnFailure();
        encounter.OnSuccess();
        Assert.Equal(invalidity == "nonparticipant-off-mission" ? (byte)4 : (byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
        Assert.DoesNotContain(862u, _player.CharacterEntity.CompletedMissions);
    }

    [Theory]
    [InlineData(862u, 803u, 19u)]
    [InlineData(1010u, 1171u, 4u)]
    public void InstanceBossKilledWhileNobodyStoodInTheArena_StillCreditsThePlayerOnTheInstanceMission(uint mission, uint zone, uint order)
    {
        // Round 28 (dungeon.matrix EARLY_ORDER, 1010 "Complete Mission" soft-lock): the boss died with no arena
        // enrollment (long-range kill); the player of the private story instance must still get the bound row.
        var state = ArrangeExactStage(mission, zone, order);
        var far = _player.CharacterEntity!.Position + new System.Numerics.Vector3(400, 0, 0);
        var encounter = new TitanBossEncounter(_shard, 771104, [], far, ConfigFor(zone));
        _shard.Encounters[encounter.EntityId] = encounter;
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.SecondaryBossEntity?.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.Contains(_player, encounter.Participants);
        Assert.True(state.InstanceEncounterWon || state.CurrentStageOrder > order || state.Status == 3);
    }

    [Fact]
    public void Exact863_DuoWrapperRequiresBothConfiguredBossesDefeated()
    {
        var state = ArrangeExactStage(863, 1151, 3);
        var encounter = new TitanBossEncounter(_shard, 771102, [_player], _player.CharacterEntity!.Position, ConfigFor(1151));
        _shard.Encounters[encounter.EntityId] = encounter;
        Assert.NotNull(encounter.SecondaryBossEntity);
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
        encounter.SecondaryBossEntity.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.Equal((byte)3, state.Status);
    }

    [Fact]
    public void SyntheticAdversarialMutationOfExact862BossRow_CannotAuthorizeAnotherAction()
    {
        var state = ArrangeExactStage(862, 803, 19);
        var active = Assert.Single(state.GetCurrentStageObjectives());
        active.Title = "Hack the console"; // Deliberate synthetic schema drift; never claimed as an SDB row.
        active.Description = "Activate the console";
        Win(803);
        Assert.Equal((byte)2, state.Status);
        Assert.Equal((byte)1, active.Status);
    }

    [Fact]
    public void Exact862_NonregisteredEncounterCannotCreditVictory()
    {
        var state = ArrangeExactStage(862, 803, 19);
        var encounter = new TitanBossEncounter(_shard, 771103, [_player], _player.CharacterEntity!.Position, ConfigFor(803));
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
    }

    [Fact]
    public void Exact862_AuthoritativeEncounterInWrongShardZoneCannotCreditVictory()
    {
        var state = ArrangeExactStage(862, 803, 19);
        _shard.ZoneId = 1114;
        Win(803);
        Assert.Equal((byte)2, state.Status);
        Assert.False(state.InstanceEncounterWon);
    }

    [Fact]
    public void SyntheticMixedStage_BossVictoryLeavesAnUnrelatedConsolePending()
    {
        var state = ArrangeExactStage(862, 803, 19);
        var console = new ObjectiveProgress
        {
            ObjectiveIdx = 1000, Order = 19, Status = 1,
            Title = "Hack console", Description = "Activate the console"
        }; // Synthetic adversarial companion, not an extracted SDB objective.
        Assert.True(state.Objectives.TryAdd(console.ObjectiveIdx, console));
        Win(803);
        Assert.Equal((byte)2, state.Status);
        Assert.Equal((byte)1, console.Status);
        Assert.Equal(0u, console.CurrentCount);
        Assert.DoesNotContain(862u, _player.CharacterEntity!.CompletedMissions);
    }

    [Fact]
    public void EncounterTerminalVictory_CannotAwardAgainAfterPhaseFieldReset()
    {
        ArrangeExactStage(862, 803, 19);
        var encounter = Win(803);
        uint xp = _player.CharacterEntity!.ProgressionXp;
        // Reflection models a stale scheduler/debug phase overwrite. Production callers
        // cannot set CurrentPhase; the terminal guard must still prevent duplicate rewards.
        typeof(TitanBossEncounter).GetProperty(nameof(TitanBossEncounter.CurrentPhase))!
            .SetValue(encounter, TitanPhase.CombatPhase1);
        encounter.OnSuccess();
        Assert.Equal(xp, _player.CharacterEntity.ProgressionXp);
        Assert.Equal(1, _player.CharacterEntity.CompletedMissions.Count(x => x == 862));
    }

    private TitanBossEncounter Win(uint zone)
    {
        var encounter = new TitanBossEncounter(_shard, 771100, [_player], _player.CharacterEntity!.Position, ConfigFor(zone));
        _shard.Encounters[encounter.EntityId] = encounter;
        Assert.NotNull(encounter.BossEntity);
        encounter.BossEntity.SetCurrentHealth(0);
        encounter.SecondaryBossEntity?.SetCurrentHealth(0);
        encounter.OnSuccess();
        return encounter;
    }

    private static TitanEncounterConfig ConfigFor(uint zone) => TitanBossEncounter.GetDefaultConfig(zone switch
    {
        1114 => TitanType.ChosenHarbinger,
        1099 => TitanType.ExtractionCarrier,
        803 => TitanType.Agrievan,
        1151 => TitanType.AliyanTarantus,
        1171 => TitanType.GateKeeper,
        833 => TitanType.BlackwaterCore,
        1181 => TitanType.CoreTitan,
        1008 => TitanType.CryoMech,
        1007 => TitanType.OphanimOverseer,
        _ => throw new ArgumentOutOfRangeException(nameof(zone))
    });

    private PlayerMissionState ArrangeExactStage(uint mission, uint zone, uint order)
    {
        DataUtils.Init();
        _shard.ZoneId = zone;
        _player.CurrentZone = DataUtils.GetZone(zone);
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "research", "testing", "runs", "release-readiness-20261011", "mission-objectives.json"))) root = root.Parent;
        Assert.NotNull(root);
        var path = Path.Combine(root!.FullName, "research", "testing", "runs", "release-readiness-20261011", "mission-objectives.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var rows = doc.RootElement.EnumerateArray().Where(r => r.GetProperty("mission_id").GetUInt32() == mission)
            .OrderBy(r => r.GetProperty("order").GetUInt32()).ThenBy(r => r.GetProperty("row_ordinal").GetUInt32())
            .Select(r => new MissionObjective
            {
                MissionId = mission, Order = r.GetProperty("order").GetUInt32(),
                WaypointId = r.GetProperty("waypoint_id").GetUInt32(),
                Name = r.GetProperty("name").GetString()!.TrimEnd('\0'),
                Description = r.GetProperty("description").GetString()!.TrimEnd('\0'),
                HasUiPopup = r.GetProperty("has_ui_popup").GetByte()
            }).ToList();
        Assert.NotEmpty(rows);
        Assert.Contains(rows, r => r.Order == order);
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [mission] = new() { Id = mission } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [mission] = rows });
        Assert.True(_service.ActivateMission(_player, mission));
        var state = _service.GetPlayerMission(_player.PlayerId, mission);
        state.CurrentStageOrder = order;
        state.ActivatedAtMs = 0;
        foreach (var obj in state.Objectives.Values)
        {
            obj.Status = obj.Order < order ? (byte)2 : obj.Order == order ? (byte)1 : (byte)0;
            obj.CurrentCount = obj.Order < order ? obj.TargetCount : 0;
        }
        return state;
    }

    private static string ObjectiveDigest(PlayerMissionState state) =>
        string.Join("|", state.Objectives.Values.OrderBy(o => o.ObjectiveIdx).Select(o => $"{o.ObjectiveIdx}:{o.Status}:{o.CurrentCount}"));

    public void Dispose()
    {
        LocalCharacterPersistence.FlushMissionWritesAsync(2002).GetAwaiter().GetResult();
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        _guard.Dispose();
        // Keep this unique fixture: inventory writes may still own its .tmp after the mission
        // queue drains. Deleting concurrently would turn positive gameplay assertions into
        // teardown I/O failures. This path is never the repository's canonical character file.
    }
}

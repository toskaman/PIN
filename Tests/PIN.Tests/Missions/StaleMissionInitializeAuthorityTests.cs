using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Serilog;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public sealed class StaleMissionInitializeAuthorityTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "stale-initialize-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly List<FakeShard> _shards = [];
    private FakeShard _shard = null!;
    private TestPlayer _player = null!;
    private MissionService _service = null!;

    public StaleMissionInitializeAuthorityTests()
    {
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Lifetime QA\",\"ActiveMissionId\":0}]");
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [90001] = new() { Id = 90001 }, [90002] = new() { Id = 90002 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [90001] = [new() { MissionId = 90001, Order = 0, Name = "Kill 3 Chosen" }, new() { MissionId = 90001, Order = 1, Name = "Return to officer" }],
            [90002] = [new() { MissionId = 90002, Order = 0, Name = "Reach terminal" }],
        });
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
        Session();
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("service")]
    [InlineData("assigned")]
    [InlineData("body_shard")]
    [InlineData("missing_body")]
    public void StaleInitializeRejectsBeforeHydrationPacketsMarkersAndWrites(string mismatch)
    {
        Seed();
        Session();
        var body = _player.CharacterEntity!;
        body.ActiveMissionId = 123456;
        body.CompletedMissions.Add(765432);
        string durable = Durable();
        Invalidate(mismatch);
        _player.SequencedMessages.Clear();
        _service.InitializePlayerMissions(_player);
        Drain();
        Assert.Empty(_service.GetPlayerMissions(1001));
        Assert.Equal(123456u, body.ActiveMissionId);
        Assert.Equal(new uint[] { 765432 }, body.CompletedMissions);
        Assert.Empty(_player.SequencedMessages);
        Assert.Equal(durable, Durable());
        Assert.Equal(0ul, body.ProgressionXp);
    }

    [Theory]
    [InlineData("replaced")]
    [InlineData("service")]
    [InlineData("assigned")]
    [InlineData("body")]
    public void OwnershipChangedDuringPriorWriterFlushCannotRestoreOrWrite(string mismatch)
    {
        Seed();
        Session();
        var originalBody = _player.CharacterEntity!;
        originalBody.ActiveMissionId = 123456;
        var durableRecord = LocalCharacterPersistence.LoadCharacter(2002)!;
        object fileLock = typeof(LocalCharacterPersistence).GetField("FileLock", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Exception? error = null;
        var started = new ManualResetEventSlim();
        var initializer = new Thread(() =>
        {
            try { started.Set(); _service.InitializePlayerMissions(_player); }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        bool blocked = false;
        Task<bool>? writer = null;
        Monitor.Enter(fileLock);
        try
        {
            writer = LocalCharacterPersistence.QueueMissionCheckpoint(2002, durableRecord.ActiveMissionId,
                durableRecord.ActiveMissionStates, durableRecord.CompletedMissions);
            Assert.Same(writer, LocalCharacterPersistence.FlushMissionWritesAsync(2002));
            Assert.False(writer.IsCompleted);
            Assert.Same(_player, _shard.Clients[1001]);
            Assert.Same(_shard, originalBody.Shard);
            initializer.Start();
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            blocked = SpinWait.SpinUntil(() => (initializer.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5));
            Assert.Same(writer, LocalCharacterPersistence.FlushMissionWritesAsync(2002));
            Assert.False(writer.IsCompleted); // It cannot pass the real flush while this exact worker is pending.
            if (mismatch == "body") _player.CharacterEntity = NewBody(_player, _shard);
            else Invalidate(mismatch);
        }
        finally
        {
            Monitor.Exit(fileLock);
            if (initializer.ThreadState != ThreadState.Unstarted)
                Assert.True(initializer.Join(TimeSpan.FromSeconds(10)), "Initializer must terminate after writer release");
            started.Dispose();
        }
        Assert.True(blocked, "Initialization must block on the observed prior writer");
        Assert.Null(error);
        Assert.True(writer!.GetAwaiter().GetResult());
        Drain();
        Assert.Empty(_service.GetPlayerMissions(1001));
        Assert.Equal(123456u, originalBody.ActiveMissionId);
        Assert.Empty(_player.SequencedMessages);
        Assert.Equal(JsonSerializer.Serialize(durableRecord.ActiveMissionStates), JsonSerializer.Serialize(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates));
        Assert.Equal(durableRecord.ActiveMissionId, LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionId);
    }

    [Fact]
    public void OldInitializeDoesNotConsumeNewPlayersRecordedMappedArrival()
    {
        GameServer.Test.DataUtils.Init();
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [862] = new() { Id = 862 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [862] = [new() { MissionId = 862, Order = 2, Name = "Enter Instance", Description = "Take the Transport to the Faulkner" },
                new() { MissionId = 862, Order = 3, Name = "Await orders" }],
        });
        _shard.ZoneId = 803;
        _player.CurrentZone = GameServer.Test.DataUtils.GetZone(803);
        var old = _player;
        _player = NewPlayer(_shard);
        _player.CurrentZone = old.CurrentZone;
        _shard.Clients[1001] = _player;
        _service.OnPlayerEnteredZone(_player, 803);
        _service.InitializePlayerMissions(old);
        _service.InitializePlayerMissions(_player);
        var mission = _service.GetPlayerMission(1001, 862);
        Assert.NotNull(mission);
        Assert.Equal(3u, mission.CurrentStageOrder);
        Assert.Empty(old.SequencedMessages);
        Assert.Equal(0ul, _player.CharacterEntity!.ProgressionXp);
    }

    [Fact]
    public void OldDisconnectCannotRemoveNewOwnerMissionMapOrPendingEntry()
    {
        Assert.True(_service.ActivateMission(_player, 90001));
        var old = _player;
        _player = NewPlayer(_shard);
        _shard.Clients[1001] = _player;
        var state = new ConcurrentDictionary<uint, PlayerMissionState>();
        state[90002] = new PlayerMissionState { MissionId = 90002, Status = 2, CurrentStageOrder = 0 };
        _service.ImportPlayerState(1001, state);
        string durable = DurableAfterDrain();
        _shard.MigrateOut(old); // Isolate old event; FakeShard does not alter current membership.
        Drain();
        Assert.Same(state[90002], _service.GetPlayerMission(1001, 90002));
        Assert.Same(_player, _shard.Clients[1001]);
        Assert.Equal(durable, Durable());
    }

    [Fact]
    public void LegitimateDetachedDisconnectPersistsFinalPartialProgressOnce()
    {
        Assert.True(_service.ActivateMission(_player, 90001));
        var state = _service.GetPlayerMission(1001, 90001);
        state.Objectives[1].CurrentCount = 2;
        state.Objectives[1].TargetCount = 3;
        state.Objectives[1].Percentage = 2f / 3;
        _shard.Clients.Remove(1001); // Real Shard removes membership before notification.
        _shard.MigrateOut(_player);
        Drain();
        Assert.Equal(2u, Assert.Single(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates).Objectives[0].CurrentCount);
        string durable = Durable();
        _shard.MigrateOut(_player);
        Drain();
        Assert.Empty(_service.GetPlayerMissions(1001));
        Assert.Equal(durable, Durable());
    }

    [Fact]
    public void FreshDeferredEntryDisconnectClearsLifetimeWithoutEmptyReplacementWrite()
    {
        GameServer.Test.DataUtils.Init();
        _shard.ZoneId = 803;
        _player.CurrentZone = GameServer.Test.DataUtils.GetZone(803);
        string before = File.ReadAllText(_path);
        _service.OnPlayerEnteredZone(_player, 803);
        var pending = (System.Collections.IDictionary)typeof(MissionService)
            .GetField("_pendingInstanceArrivals", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_service)!;
        Assert.Equal(1, pending.Count);
        _shard.Clients.Remove(1001);
        _shard.MigrateOut(_player);
        Drain();
        Assert.Equal(0, pending.Count);
        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public void EnteringOnlyDisconnectClearsMatchingReadinessWithoutEmptyWrite()
    {
        GameServer.Test.DataUtils.Init();
        _shard.ZoneId = 803;
        _player.CurrentZone = GameServer.Test.DataUtils.GetZone(803);
        string before = File.ReadAllText(_path);
        _service.OnPlayerEnteringZone(_player, 803);
        var required = (System.Collections.IDictionary)typeof(MissionService)
            .GetField("_returnRewardReadinessRequired", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_service)!;
        Assert.Equal(1, required.Count);
        _shard.Clients.Remove(1001);
        _shard.MigrateOut(_player);
        Drain();
        Assert.Equal(0, required.Count);
        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActualShardOldPlayerWithReusedSocketCannotSaveOrDetachCurrentOwner(bool sameCharacter)
    {
        using var shard = new Shard(60, 881, new GameServerSettings { ZoneId = 448, LoadMapsCollision = false, LoadZoneEntities = false }, new NullSender(), new LoggerConfiguration().CreateLogger());
        var old = NewPlayer(shard);
        var current = NewPlayer(shard, sameCharacter ? 2002ul : 3002ul);
        shard.Clients[old.SocketId] = current;
        shard.Entities[current.CharacterEntity!.EntityId] = current.CharacterEntity;
        int departures = 0;
        shard.PlayerDisconnected += _ => departures++;
        string before = File.ReadAllText(_path);
        Assert.False(shard.MigrateOut(old));
        Assert.Same(current, shard.Clients[old.SocketId]);
        Assert.Same(current.CharacterEntity, shard.Entities[current.CharacterEntity.EntityId]);
        Assert.Equal(before, File.ReadAllText(_path));
        Assert.Equal(0, departures);
    }

    [Fact]
    public void ActualShardGhostReplacedByANewerSessionLeavesTheLiveCharacterAndItsSaveAlone_BUG0145()
    {
        // A client killed/crashed, then logged in again: the old session (ghost) is evicted later, while the new
        // session of the same character is live in the same shard with an entity under the same id.
        using var shard = new Shard(60, 884, new GameServerSettings { ZoneId = 448, LoadMapsCollision = false, LoadZoneEntities = false }, new NullSender(), new LoggerConfiguration().CreateLogger());
        var ghost = NewPlayer(shard);
        ghost.SocketId = 11;
        ghost.Status = IPlayer.PlayerStatus.Playing;
        ghost.Inventory.SetResource(10, 99);
        var live = NewPlayer(shard);
        live.SocketId = 12;
        shard.Clients[ghost.SocketId] = ghost;
        shard.Clients[live.SocketId] = live;
        shard.Entities[live.CharacterEntity!.EntityId] = live.CharacterEntity;
        int departures = 0;
        shard.PlayerDisconnected += _ => departures++;
        string before = File.ReadAllText(_path);

        Assert.True(shard.MigrateOut(ghost));
        Drain();

        Assert.False(shard.Clients.ContainsKey(ghost.SocketId));
        Assert.Same(live, shard.Clients[live.SocketId]);
        Assert.Same(live.CharacterEntity, shard.Entities[live.CharacterEntity.EntityId]);
        Assert.Equal(before, File.ReadAllText(_path)); // no stale session/inventory save over the live character
        Assert.Equal(1, departures);
    }

    [Fact]
    public void ActualShardMissingPlayerDoesNotSaveOrSignalDisconnect()
    {
        using var shard = new Shard(60, 882, new GameServerSettings { ZoneId = 448, LoadMapsCollision = false, LoadZoneEntities = false }, new NullSender(), new LoggerConfiguration().CreateLogger());
        var player = NewPlayer(shard);
        int departures = 0;
        shard.PlayerDisconnected += _ => departures++;
        string before = File.ReadAllText(_path);
        Assert.False(shard.MigrateOut(player));
        Assert.Equal(before, File.ReadAllText(_path));
        Assert.Equal(0, departures);
    }

    [Fact]
    public void ActualShardOwnedDepartureSavesFinalMissionSessionInventoryAndSignalsOnce()
    {
        using var grpc = new GrpcBootstrap();
        using var shard = new Shard(60, 883, new GameServerSettings { ZoneId = 448, LoadMapsCollision = false, LoadZoneEntities = false }, new NullSender(), new LoggerConfiguration().CreateLogger());
        var player = NewPlayer(shard);
        shard.Clients[player.SocketId] = player;
        var controller = new MissionAndMarkerController();
        controller.Init(player, player, shard, new LoggerConfiguration().CreateLogger());
        Assert.True(shard.Missions.ActivateMission(player, 90001));
        player.Inventory.SetResource(10, 15);
        player.Status = IPlayer.PlayerStatus.Playing; // Real SaveNow requires completed login, independent of Clients membership.
        var mission = shard.Missions.GetPlayerMission(1001, 90001);
        mission.Objectives[1].CurrentCount = 2;
        mission.Objectives[1].TargetCount = 3;
        int departures = 0;
        shard.PlayerDisconnected += value =>
        {
            Assert.Same(player, value);
            Assert.False(shard.Clients.ContainsKey(player.SocketId));
            departures++;
        };
        Assert.True(shard.MigrateOut(player));
        Drain();
        var saved = LocalCharacterPersistence.LoadCharacter(2002)!;
        Assert.Equal(448u, saved.LastZoneId);
        Assert.Equal(15u, saved.Crystite);
        Assert.Equal(2u, Assert.Single(saved.ActiveMissionStates).Objectives[0].CurrentCount);
        Assert.Equal(1, departures);
        string durable = File.ReadAllText(_path);
        Assert.False(shard.MigrateOut(player));
        Drain();
        Assert.Equal(durable, File.ReadAllText(_path));
        Assert.Equal(1, departures);
    }

    [Theory]
    [InlineData(862u, 803u, 9u)]
    [InlineData(506u, 1008u, 3u)]
    [InlineData(502u, 1007u, 3u)]
    public void RejectedStaleInitializePreservesExactAuthoredCheckpointAndGenuineVictory(uint missionId, uint zoneId, uint stage)
    {
        GameServer.Test.DataUtils.Init();
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        const string corpus = "research/testing/runs/release-readiness-20261011/mission-objectives.json";
        while (root != null && !File.Exists(Path.Combine(root.FullName, corpus))) root = root.Parent;
        Assert.NotNull(root);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root!.FullName, corpus)));
        var ids = new[] { missionId, 815u, 850u };
        var definitions = doc.RootElement.EnumerateArray().Where(row => ids.Contains(row.GetProperty("mission_id").GetUInt32()))
            .GroupBy(row => row.GetProperty("mission_id").GetUInt32()).ToDictionary(group => group.Key,
                group => group.OrderBy(row => row.GetProperty("order").GetUInt32()).ThenBy(row => row.GetProperty("row_ordinal").GetUInt32())
                    .Select(row => new MissionObjective { MissionId = group.Key, Order = row.GetProperty("order").GetUInt32(),
                        WaypointId = row.GetProperty("waypoint_id").GetUInt32(), Name = row.GetProperty("name").GetString()!.TrimEnd('\0'),
                        Description = row.GetProperty("description").GetString()!.TrimEnd('\0'), HasUiPopup = row.GetProperty("has_ui_popup").GetByte() }).ToList());
        SDBInterface.SetMissionsForTesting(ids.ToDictionary(id => id, id => new Mission { Id = id, Frequency = 1 }));
        SDBInterface.SetMissionObjectivesForTesting(definitions);
        Session();
        _shard.ZoneId = zoneId;
        _player.CurrentZone = GameServer.Test.DataUtils.GetZone(zoneId);
        Assert.True(_service.ActivateMission(_player, missionId));
        var mission = _service.GetPlayerMission(1001, missionId);
        while (mission.CurrentStageOrder < stage)
        {
            var active = mission.Objectives.Values.Where(row => row.Status == 1 && row.Order == mission.CurrentStageOrder).ToList();
            Assert.NotEmpty(active);
            foreach (var row in active) Assert.True(_service.CompleteObjective(_player, missionId, row.ObjectiveIdx));
        }
        if (missionId == 862) Assert.True(_service.UpdateObjectiveProgress(_player, missionId, 10, 2, 3));
        else
        {
            var config = TitanBossEncounter.GetDefaultConfig(missionId == 506 ? TitanType.CryoMech : TitanType.OphanimOverseer)
                with { RewardXp = 0, RewardCrystite = 0, RewardAmp = 0 };
            var encounter = new TitanBossEncounter(_shard, _shard.GetNextGuid(), [_player], _player.CharacterEntity!.Position, config);
            _shard.Encounters[encounter.EntityId] = encounter;
            encounter.BossEntity!.SetCurrentHealth(0);
            encounter.OnSuccess();
            Assert.True(mission.InstanceEncounterWon);
            Assert.Equal(1, mission.InstanceEncounterVictoryVersion);
        }
        Assert.True(_service.ActivateMission(_player, 815));
        Assert.True(_service.ActivateSecondaryMission(_player, 850));
        _player.CharacterEntity!.CompletedMissions.Add(495);
        _shard.MigrateOut(_player);
        Drain();
        string saved = File.ReadAllText(_path);
        Session();
        _shard.Clients.Clear();
        _service.InitializePlayerMissions(_player);
        Drain();
        Assert.Empty(_service.GetPlayerMissions(1001));
        Assert.Empty(_player.SequencedMessages);
        Assert.Equal(saved, File.ReadAllText(_path)); // Includes every objective/count/proof, secondary, primary and completed ID.
        Assert.Equal(0ul, _player.CharacterEntity!.ProgressionXp);
    }

    private void Seed()
    {
        Assert.True(_service.ActivateMission(_player, 90001));
        Assert.True(_service.UpdateObjectiveProgress(_player, 90001, 1, 2, 3));
        Assert.True(_service.ActivateSecondaryMission(_player, 90002));
        _player.CharacterEntity!.CompletedMissions.Add(123);
        _shard.MigrateOut(_player);
        Drain();
    }

    private void Session()
    {
        _shard = new FakeShard();
        _shards.Add(_shard);
        _player = NewPlayer(_shard);
        _shard.Clients[1001] = _player;
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        var controller = new MissionAndMarkerController();
        controller.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
    }

    private static TestPlayer NewPlayer(IShard shard, ulong characterId = 2002)
    {
        var player = new TestPlayer(shard) { PlayerId = 1001, CharacterId = characterId };
        player.CharacterEntity = NewBody(player, shard);
        player.Inventory = new CharacterInventory(shard, player, player.CharacterEntity);
        return player;
    }

    private static CharacterEntity NewBody(TestPlayer player, IShard shard)
    {
        var body = new CharacterEntity(shard, player.CharacterId) { Position = new Vector3(100, 100, 10) };
        body.SetControllingPlayer(player);
        return body;
    }

    private void Invalidate(string mismatch)
    {
        switch (mismatch)
        {
            case "removed": _shard.Clients.Clear(); break;
            case "replaced": _shard.Clients[1001] = NewPlayer(_shard); break;
            case "service": _shard.Missions = new MissionService(_shard, _shard.EventBus); break;
            case "assigned": _player.ReassignShard(new FakeShard()); break;
            case "body_shard": _player.CharacterEntity!.RehomeTo(new FakeShard()); break;
            case "missing_body": _player.CharacterEntity = null; break;
            default: throw new ArgumentOutOfRangeException(nameof(mismatch));
        }
    }

    private void Drain() => Assert.True(LocalCharacterPersistence.FlushMissionWritesAsync(2002).GetAwaiter().GetResult());
    private string Durable() => JsonSerializer.Serialize(LocalCharacterPersistence.LoadCharacter(2002)!);
    private string DurableAfterDrain() { Drain(); return Durable(); }

    public void Dispose()
    {
        Drain();
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        foreach (var shard in _shards)
        {
            foreach (var encounter in shard.Encounters.Values.OfType<TitanBossEncounter>()) encounter.Dispose();
            shard.Dispose();
        }
        _guard.Dispose();
    }

    private sealed class NullSender : IPacketSender
    {
        public Task<bool> SendAsync(Memory<byte> packet, System.Net.IPEndPoint endPoint) => Task.FromResult(true);
    }

    private sealed class GrpcBootstrap : IDisposable
    {
        private readonly FieldInfo _field = typeof(GameServer.GRPC.GRPCService).GetField("_channel", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly object? _previous;
        private readonly Grpc.Net.Client.GrpcChannel _channel = Grpc.Net.Client.GrpcChannel.ForAddress("http://127.0.0.1:1");

        public GrpcBootstrap()
        {
            _previous = _field.GetValue(null);
            _field.SetValue(null, _channel); // Server bootstrap normally provides an idle/disconnected channel.
        }

        public void Dispose()
        {
            _field.SetValue(null, _previous);
            _channel.Dispose();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aero.Protocol;
using AeroMessages.GSS.Character.Event;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Protocol;
using GameServer.Physics;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.Missions;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Real server Ready and serialized V74 ordering; native receipt requires the separate live run.</summary>
[Collection("StaticDB")]
public sealed class RestoredReturnReadyCacheTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "ready-return-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly List<FakeShard> _shards = [];
    private FakeShard _shard = null!;
    private MissionService _service = null!;
    private NetworkPlayer _player = null!;

    public RestoredReturnReadyCacheTests()
    {
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Ready return QA\"}]");
        DataUtils.Init();
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        SDBInterface.SetGoldenPathForTesting(new Dictionary<uint, List<GoldenPath>>());
    }

    private void Seed(uint mission, uint zone)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "research/testing/runs/release-readiness-20261011/mission-objectives.json")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        using var raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(root!.FullName, "research/testing/runs/release-readiness-20261011/mission-objectives.json")));
        var rows = raw.RootElement.EnumerateArray().Where(r => r.GetProperty("mission_id").GetUInt32() == mission)
            .OrderBy(r => r.GetProperty("order").GetUInt32()).ThenBy(r => r.GetProperty("row_ordinal").GetUInt32())
            .Select(r => new MissionObjective
            {
                MissionId = mission, Order = r.GetProperty("order").GetUInt32(), WaypointId = r.GetProperty("waypoint_id").GetUInt32(),
                Name = r.GetProperty("name").GetString()!.TrimEnd('\0'), Description = r.GetProperty("description").GetString()!.TrimEnd('\0'),
                HasUiPopup = r.GetProperty("has_ui_popup").GetByte(),
            }).ToList();
        Assert.Equal(4, rows.Count);
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [mission] = new() { Id = mission } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [mission] = rows });
        var shard = new FakeShard { ZoneId = zone };
        _shards.Add(shard);
        var player = new TestPlayer(shard) { PlayerId = 1001, CharacterId = 2002, CurrentZone = DataUtils.GetZone(zone) };
        var character = new CharacterEntity(shard, 2002) { Position = new Vector3(100, 100, 10) };
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);
        shard.Clients[player.SocketId] = player;
        shard.Entities[character.EntityId] = character;
        new MissionAndMarkerController().Init(player, player, shard, shard.Logger);
        var service = new MissionService(shard, shard.EventBus);
        shard.Missions = service;
        Assert.True(service.ActivateMission(player, mission));
        service.OnPlayerEnteredZone(player, zone);
        var config = TitanBossEncounter.GetDefaultConfig(mission == 506 ? TitanType.CryoMech : TitanType.OphanimOverseer)
            with { RewardXp = 0, RewardCrystite = 0, RewardAmp = 0 };
        var encounter = new TitanBossEncounter(shard, shard.GetNextGuid(), [player], character.Position, config);
        shard.Encounters[encounter.EntityId] = encounter;
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.True(service.GetPlayerMission(1001, mission).InstanceEncounterWon);
        Drain();
    }

    private void CreateLoadingSession(bool observeArrival = true, uint chassis = 76331)
    {
        _shard = new FakeShard { ZoneId = 448 };
        _shard.Settings.GssProtocolVersion = GssVersion.V74;
        _shards.Add(_shard);
        _player = new NetworkPlayer(new IPEndPoint(IPAddress.Loopback, 23001), 1, _shard.Logger);
        _player.Init(_shard);
        Set(nameof(NetworkPlayer.PlayerId), 1001ul);
        Set(nameof(NetworkPlayer.CharacterId), 2002ul);
        Set(nameof(NetworkPlayer.CurrentZone), DataUtils.GetZone(448));
        Set(nameof(NetworkPlayer.Status), IPlayer.PlayerStatus.Loading);
        Set(nameof(NetworkPlayer.NetClientStatus), ClientStatus.Connected);
        var character = new CharacterEntity(_shard, 2002)
        {
            Position = new Vector3(-380, -428, 428.5f), EliteRank = 3, EliteXp = 17, ElitePoints = 2,
            CurrentLoadout = new CharacterLoadout { ChassisID = chassis },
        };
        Set(nameof(NetworkPlayer.CharacterEntity), character);
        character.SetControllingPlayer(_player);
        _player.Inventory = new CharacterInventory(_shard, _player, character);
        _shard.Clients[_player.SocketId] = _player;
        _shard.Entities[character.EntityId] = character;
        new MissionAndMarkerController().Init(_player, _player, _shard, _shard.Logger);
        _service = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _service;
        if (observeArrival)
        {
            _service.OnPlayerEnteredZone(_player, 448);
        }
    }

    private void Set(string property, object value) => typeof(NetworkPlayer).GetProperty(property)!.SetValue(_player, value);

    private string Rewards() => JsonSerializer.Serialize(new
    {
        _player.CharacterEntity.CurrentLevel, _player.CharacterEntity.ProgressionXp, _player.CharacterEntity.EliteRank,
        _player.CharacterEntity.EliteXp, _player.CharacterEntity.ElitePoints,
        Items = _player.Inventory.Items.Values.OrderBy(i => i.GUID).Select(i => new { i.GUID, i.SdbId }).ToArray(),
        Resources = _player.Inventory.Resources.OrderBy(i => i.Key).Select(i => new { i.Key, i.Value.Quantity }).ToArray(),
    });

    private bool IsPacket<T>(byte[] packet)
    {
        Assert.True(WireIds.TryGetGssWireIds(typeof(T), _shard.Settings.GssProtocolVersion, out var code, out var id));
        return packet.Length >= 13 && packet[4] == code && packet[12] == id;
    }

    [Theory]
    [InlineData(506u, 1008u, 76331u)]
    [InlineData(502u, 1007u, 75772u)]
    public void RestoredReturnWaitsForActualReadyAndEliteInitializationBeforeReward(uint mission, uint zone, uint chassis)
    {
        Seed(mission, zone);
        CreateLoadingSession(chassis: chassis);
        string before = Rewards();
        _service.InitializePlayerMissions(_player);
        var state = _service.GetPlayerMission(1001, mission);
        Assert.Equal(2, state.Status);
        Assert.True(state.InstanceEncounterWon);
        Assert.Equal(before, Rewards());
        Assert.DoesNotContain(mission, _player.CharacterEntity.CompletedMissions);
        _service.InitializePlayerMissions(_player);
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(before, Rewards());
        _player.SequencedMessages.Clear();
        _player.Ready(); // Production method, including the existing Elite initialization sends.
        Assert.Equal(3, state.Status);
        Assert.False(state.InstanceEncounterWon);
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == mission));
        var packets = _player.SequencedMessages.Select(m => m.ToArray()).ToList();
        int init = packets.FindIndex(IsPacket<EliteLevels_InitAllFrames>);
        int refresh = packets.FindIndex(IsPacket<ProgressionXPRefresh>);
        int reward = packets.FindIndex(IsPacket<RewardInfo>);
        Assert.True(init >= 0 && refresh > init && reward > refresh, "V74 Elite initialization must precede mission XP and reward notifications");
        var decoded = new EliteLevels_InitAllFrames();
        decoded.Unpack(packets[init].AsSpan(13));
        Assert.Equal(chassis, decoded.CurrentFrame_Id);
        var frame = Assert.Single(decoded.Frames.Where(f => f.ChassisId_1 == chassis));
        Assert.Equal(chassis, frame.ChassisId_2);
        Assert.Equal(3u, frame.EliteRank);
        Assert.Equal(17u, frame.EliteXP);
        Assert.Equal(3u, _player.CharacterEntity.EliteRank);
        Assert.Equal(17u, _player.CharacterEntity.EliteXp);
        string after = Rewards();
        _service.InitializePlayerMissions(_player);
        _service.OnPlayerEnteredZone(_player, 448);
        _player.Ready();
        _player.Ready();
        Assert.Equal(after, Rewards());
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == mission));
        Drain();
        var durable = LocalCharacterPersistence.LoadCharacter(2002)!;
        Assert.Single(durable.CompletedMissions.Where(id => id == mission));
        Assert.DoesNotContain(durable.ActiveMissionStates, s => s.MissionId == mission);
    }

    [Theory]
    [InlineData(506u, 1008u)]
    [InlineData(502u, 1007u)]
    public void BarePlayingStatusAndRepeatedArrivalCannotBypassRestoredReadyGate(uint mission, uint zone)
    {
        Seed(mission, zone);
        CreateLoadingSession();
        string before = Rewards();
        _service.InitializePlayerMissions(_player);
        Set(nameof(NetworkPlayer.Status), IPlayer.PlayerStatus.Playing); // Adversarial status mutation without actual cache initialization.
        _service.OnPlayerEnteredZone(_player, 448);
        _service.InitializePlayerMissions(_player);
        Assert.Equal(before, Rewards());
        Assert.Equal(2, _service.GetPlayerMission(1001, mission).Status);
        Assert.DoesNotContain(mission, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void DisconnectBeforeReadyRetainsTrustedDurableProofAndCannotRewardOldPlayer()
    {
        Seed(506, 1008);
        CreateLoadingSession();
        string before = Rewards();
        _service.InitializePlayerMissions(_player);
        _shard.MigrateOut(_player);
        _shard.Clients.Remove(_player.SocketId);
        Drain();
        var saved = Assert.Single(LocalCharacterPersistence.LoadCharacter(2002)!.ActiveMissionStates);
        Assert.True(saved.InstanceEncounterWon);
        Assert.Equal(1, saved.InstanceEncounterVictoryVersion);
        _player.Ready();
        Assert.Equal(before, Rewards());
        Assert.DoesNotContain(506u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void ActualReadyWithoutObservedArrivalCannotInventReturn()
    {
        Seed(506, 1008);
        CreateLoadingSession(observeArrival: false);
        _service.InitializePlayerMissions(_player);
        string before = Rewards();
        _player.Ready();
        Assert.Equal(before, Rewards());
        Assert.True(_service.GetPlayerMission(1001, 506).InstanceEncounterWon);
        Assert.DoesNotContain(506u, _player.CharacterEntity.CompletedMissions);
        _service.OnPlayerEnteredZone(_player, 448); // A genuine arrival callback in the same already-ready zone is sufficient.
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == 506));
        string after = Rewards();
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(after, Rewards());
    }

    [Fact]
    public void ObservedArrivalAndActualReadyBeforeMissionHydrationAreRetainedUntilRestore()
    {
        Seed(506, 1008);
        CreateLoadingSession();
        _player.Ready();
        Assert.Null(_service.GetPlayerMission(1001, 506));
        Assert.DoesNotContain(506u, _player.CharacterEntity.CompletedMissions);
        _service.InitializePlayerMissions(_player);
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == 506));
    }

    [Fact]
    public void DailyOnlyStateCannotConsumeObservedArrivalBeforeTrustedCheckpointHydration()
    {
        Seed(506, 1008);
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>
        {
            [506] = SDBInterface.GetMission(506)!, [990] = new() { Id = 990, Frequency = 3 },
        });
        CreateLoadingSession();
        // A genuinely uninitialized daily dictionary, not ImportPlayerState's authoritative hydrated transfer.
        var dictionaries = (ConcurrentDictionary<ulong, ConcurrentDictionary<uint, PlayerMissionState>>)typeof(MissionService)
            .GetField("_playerMissions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_service)!;
        dictionaries[1001] = new ConcurrentDictionary<uint, PlayerMissionState>(new Dictionary<uint, PlayerMissionState>
        {
            [990] = new() { MissionId = 990, Status = 2 },
        });
        _player.Ready();
        Assert.Null(_service.GetPlayerMission(1001, 506));
        _service.InitializePlayerMissions(_player);
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == 506));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealEnterZoneInvalidatesPriorReadyEvenForSameZone(bool sameZone)
    {
        Seed(506, 1008);
        CreateLoadingSession(observeArrival: false);
        _shard.Physics = new PhysicsEngine(new PhysicsEngineSettings
        {
            ZoneId = 448, MapsPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\maps",
            AssetDBPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\assetdb", LoadMapsCollision = false,
        }, _shard.EventBus);
        _service.InitializePlayerMissions(_player);
        _player.Ready(); // Legitimate previous readiness, with no return arrival yet.
        if (!sameZone)
        {
            Set(nameof(NetworkPlayer.CurrentZone), DataUtils.GetZone(1008));
        }

        string before = Rewards();
        _player.EnterZone(DataUtils.GetZone(448)); // Real method invokes arrival while previous Status was Playing.
        Assert.Equal(IPlayer.PlayerStatus.Loading, _player.Status);
        Assert.Equal(before, Rewards());
        Assert.True(_service.GetPlayerMission(1001, 506).InstanceEncounterWon);
        _player.Ready();
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == 506));
    }

    [Fact]
    public void ImportedLiveVictoryWaitsForDestinationReadyDuringRealEnterZone()
    {
        Seed(506, 1008);
        var source = _shards[0];
        var liveState = source.Missions.ExportPlayerState(1001);
        CreateLoadingSession(observeArrival: false);
        _service.ImportPlayerState(1001, liveState);
        Assert.True(_service.GetPlayerMission(1001, 506).InstanceEncounterWon);
        _player.Ready();
        _shard.Physics = new PhysicsEngine(new PhysicsEngineSettings
        {
            ZoneId = 448, MapsPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\maps",
            AssetDBPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\assetdb", LoadMapsCollision = false,
        }, _shard.EventBus);
        Set(nameof(NetworkPlayer.CurrentZone), DataUtils.GetZone(1008));
        string before = Rewards();
        _player.EnterZone(DataUtils.GetZone(448));
        Assert.Equal(before, Rewards());
        Assert.True(_service.GetPlayerMission(1001, 506).InstanceEncounterWon);
        _player.Ready();
        Assert.Single(_player.CharacterEntity.CompletedMissions.Where(id => id == 506));
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("service")]
    [InlineData("zone")]
    [InlineData("bodyShard")]
    [InlineData("disconnected")]
    public void ActualReadyCannotConsumeRestoredReturnForStaleIdentity(string mismatch)
    {
        Seed(506, 1008);
        CreateLoadingSession();
        _service.InitializePlayerMissions(_player);
        string before = Rewards();
        switch (mismatch)
        {
            case "removed": _shard.Clients.Remove(_player.SocketId); break;
            case "replaced": _shard.Clients[_player.SocketId] = new TestPlayer(_shard) { PlayerId = 1001 }; break;
            case "service": _shard.Missions = new MissionService(_shard, _shard.EventBus); break;
            case "zone": Set(nameof(NetworkPlayer.CurrentZone), DataUtils.GetZone(1030)); break;
            case "bodyShard":
                var other = new FakeShard { ZoneId = 448 };
                _shards.Add(other);
                _player.CharacterEntity.RehomeTo(other);
                break;
            case "disconnected": Set(nameof(NetworkPlayer.NetClientStatus), ClientStatus.Unknown); break;
        }

        _player.Ready();
        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(before, Rewards());
        Assert.True(_service.GetPlayerMission(1001, 506).InstanceEncounterWon);
        Assert.DoesNotContain(506u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void PriorReadyTokenCannotAuthorizeReplacedCharacterBody()
    {
        Seed(506, 1008);
        CreateLoadingSession(observeArrival: false);
        _service.InitializePlayerMissions(_player);
        _player.Ready();
        var replacement = new CharacterEntity(_shard, 2002) { CurrentLoadout = new CharacterLoadout { ChassisID = 76331 } };
        replacement.SetControllingPlayer(_player);
        Set(nameof(NetworkPlayer.CharacterEntity), replacement);
        string before = Rewards();
        _service.OnPlayerEnteredZone(_player, 448);
        _service.InitializePlayerMissions(_player);
        Assert.Equal(before, Rewards());
        Assert.DoesNotContain(506u, replacement.CompletedMissions);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("service")]
    [InlineData("zone")]
    [InlineData("bodyShard")]
    public void AlreadyReadyOwnershipCannotSurviveInvalidatedServiceMembershipOrDestination(string mismatch)
    {
        Seed(506, 1008);
        CreateLoadingSession(observeArrival: false);
        _service.InitializePlayerMissions(_player);
        _player.Ready();
        string before = Rewards();
        switch (mismatch)
        {
            case "removed": _shard.Clients.Remove(_player.SocketId); break;
            case "replaced": _shard.Clients[_player.SocketId] = new TestPlayer(_shard) { PlayerId = 1001 }; break;
            case "service": _shard.Missions = new MissionService(_shard, _shard.EventBus); break;
            case "zone": Set(nameof(NetworkPlayer.CurrentZone), DataUtils.GetZone(1030)); break;
            case "bodyShard":
                var other = new FakeShard { ZoneId = 448 };
                _shards.Add(other);
                _player.CharacterEntity.RehomeTo(other);
                break;
        }

        _service.OnPlayerEnteredZone(_player, 448);
        Assert.Equal(before, Rewards());
        Assert.DoesNotContain(506u, _player.CharacterEntity.CompletedMissions);
    }

    [Fact]
    public void ArrivalForOldBodyCannotBeConsumedByReplacementBodyReady()
    {
        Seed(506, 1008);
        CreateLoadingSession();
        _service.InitializePlayerMissions(_player);
        var replacement = new CharacterEntity(_shard, 2002) { CurrentLoadout = new CharacterLoadout { ChassisID = 76331 } };
        replacement.SetControllingPlayer(_player);
        Set(nameof(NetworkPlayer.CharacterEntity), replacement);
        string before = Rewards();
        _player.Ready();
        Assert.Equal(before, Rewards());
        Assert.DoesNotContain(506u, replacement.CompletedMissions);
        _service.OnPlayerEnteredZone(_player, 448); // A new owned arrival belongs to this body.
        Assert.Single(replacement.CompletedMissions.Where(id => id == 506));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void ActualReadyDoesNotUpgradeUnknownVictoryVersion(int version)
    {
        Seed(506, 1008);
        var json = JsonNode.Parse(File.ReadAllText(_path))!.AsArray();
        json[0]!["ActiveMissionStates"]![0]!["InstanceEncounterVictoryVersion"] = version;
        File.WriteAllText(_path, json.ToJsonString());
        CreateLoadingSession();
        _service.InitializePlayerMissions(_player);
        string before = Rewards();
        _player.Ready();
        Assert.Equal(before, Rewards());
        Assert.False(_service.GetPlayerMission(1001, 506).InstanceEncounterWon);
        Assert.DoesNotContain(506u, _player.CharacterEntity.CompletedMissions);
    }

    public void Dispose()
    {
        Drain();
        foreach (var shard in _shards)
        {
            foreach (var encounter in shard.Encounters.Values.OfType<TitanBossEncounter>())
            {
                encounter.Dispose();
            }

            shard.Dispose();
        }

        // Disposing the shards can queue one last checkpoint write (disconnect); let it land before deleting the file.
        Drain();
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        _guard.Dispose();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Delete(_path);
                break;
            }
            catch (IOException) when (attempt < 20)
            {
                System.Threading.Thread.Sleep(50);
            }
            catch (IOException)
            {
                // A late background flush still holds the temp file; it lives in %TEMP%, never fail the test on cleanup.
                break;
            }
        }
    }

    private static void Drain() => Assert.True(LocalCharacterPersistence.FlushMissionWritesAsync(2002).GetAwaiter().GetResult());
}

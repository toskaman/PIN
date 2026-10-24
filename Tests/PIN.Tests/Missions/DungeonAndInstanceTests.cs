using System;
using System.Collections.Generic;
using System.Linq;
using Aero.Gen;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic.Event.EncounterView;
using AeroMessages.Matrix;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.Missions;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Serilog;
using WebHost.ClientApi.Zones;
using WebHost.ClientApi.Zones.Models;
using Xunit;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public class DungeonAndInstanceTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly BaseController _baseController;
    private readonly MissionService _missionService;

    public DungeonAndInstanceTests()
    {
        DataUtils.Init();
        _shard = new FakeShard();
        _player = new TestPlayer(_shard)
        {
            PlayerId = 1001,
            CharacterId = 2002
        };
        var character = new CharacterEntity(_shard, 1001)
        {
            Position = new System.Numerics.Vector3(0, 0, 100)
        };
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new CharacterInventory(_shard, _player, character);
        _player.CurrentZone = DataUtils.GetZone(448);

        _baseController = new BaseController();
        _baseController.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());

        _missionService = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _missionService;
        _shard.Clients[(uint)_player.PlayerId] = _player;
    }

    public void Dispose()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>());
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    [Fact]
    public void FetchQueueInfo_ReturnsAllDungeonsAndRaidQueues()
    {
        var queues = BaseController.GetAvailableQueues();
        Assert.NotNull(queues);
        Assert.True(queues.Length >= 11);

        // Raids
        Assert.Contains(queues, q => q.QueueId == 2821 && q.Gametype == "raid" && q.ZoneId == 1051); // Baneclaw
        Assert.Contains(queues, q => q.QueueId == 2721 && q.Gametype == "raid" && q.ZoneId == 1022); // Kanaloa

        // Operations (5-man)
        Assert.Contains(queues, q => q.QueueId == 3001 && q.Gametype == "mission" && q.ZoneId == 1069); // Miru
        Assert.Contains(queues, q => q.QueueId == 3002 && q.Gametype == "campaign" && q.ZoneId == 833); // Blackwater Anomaly
        Assert.Contains(queues, q => q.QueueId == 3003 && q.Gametype == "raid" && q.ZoneId == 1173); // Defense of Dredge
        Assert.Contains(queues, q => q.QueueId == 3004 && q.Gametype == "mission" && q.ZoneId == 1093); // High Tide

        // Campaign Missions (5-man / solo)
        Assert.Contains(queues, q => q.QueueId == 2101 && q.ZoneId == 1003); // Crash Down
        Assert.Contains(queues, q => q.QueueId == 2102 && q.ZoneId == 864);  // Bandit Cave
        Assert.Contains(queues, q => q.QueueId == 2121 && q.ZoneId == 1155);  // Proving Ground
        Assert.Contains(queues, q => q.QueueId == 2104 && q.ZoneId == 1007); // Power Grab
        Assert.Contains(queues, q => q.QueueId == 2105 && q.ZoneId == 1008); // Risky Business

        // Check difficulty configurations
        var miru = queues.First(q => q.QueueId == 3001);
        Assert.Equal(3, miru.Difficulties.Length); // Normal, Challenge, Hard
        Assert.All(miru.Difficulties, d => Assert.Equal(5, d.MaxPlayers));

        var baneclaw = queues.First(q => q.QueueId == 2821);
        Assert.Single(baneclaw.Difficulties);
        Assert.Equal(20, baneclaw.Difficulties[0].MaxPlayers);
    }

    [Fact]
    public void FetchQueueInfo_Handler_SendsReliableGssMessage()
    {
        var dummyPacket = new GamePacket(default, Array.Empty<byte>());
        _baseController.FetchQueueInfo(_player, _player, _player.CharacterEntity!.EntityId, dummyPacket);

        _player.NetChannels[ChannelType.ReliableGss].Process(default);
        Assert.True(!_player.SequencedMessages.IsEmpty || _player.SentPackets.Count > 0);
    }

    [Fact]
    public void MatchQueue_WarpsPlayerToTargetInstanceZone()
    {
        var matchReq = new MatchQueue
        {
            Queues = [new MatchQueueData { QueueId = 3001, DifficultyId = 0 }], // Miru (Zone 1069)
            Unk4 = [],
            Unk9 = string.Empty,
            Unk11 = string.Empty
        };
        var packet = PackAero(matchReq);

        _baseController.MatchQueue(_player, _player, _player.CharacterEntity!.EntityId, packet);

        Assert.NotNull(_player.CurrentZone);
        Assert.Equal(1069u, _player.CurrentZone.ID);
        Assert.Equal(IPlayer.PlayerStatus.Loading, _player.Status);
        Assert.True(_player.SequencedMessages.TryDequeue(out var response));
        Assert.Equal(1, response.Span[13]);
    }

    [Theory]
    [InlineData(999999u, 0u)]
    [InlineData(3001u, 999999u)]
    public void MatchQueue_RejectsUnknownQueueOrDifficulty(uint queueId, uint difficultyId)
    {
        var matchReq = new MatchQueue
        {
            Queues = [new MatchQueueData { QueueId = queueId, DifficultyId = difficultyId }],
            Unk4 = [],
            Unk9 = string.Empty,
            Unk11 = string.Empty
        };

        _baseController.MatchQueue(_player, _player, _player.CharacterEntity!.EntityId, PackAero(matchReq));

        Assert.Equal(448u, _player.CurrentZone.ID);
        Assert.True(_player.SequencedMessages.TryDequeue(out var response));
        // Reliable GSS: 4-byte channel header, 9-byte entity/message header,
        // then MatchQueueResponse.Unk1 success flag.
        Assert.Equal(0, response.Span[13]);
    }

    [Fact]
    public void ClearSavedMatchQueue_SendsClearResponse()
    {
        _player.SequencedMessages.Clear();
        _player.SentPackets.Clear();

        var dummyPacket = new GamePacket(default, Array.Empty<byte>());
        _baseController.ClearSavedMatchQueue(_player, _player, _player.CharacterEntity!.EntityId, dummyPacket);

        Assert.True(!_player.SequencedMessages.IsEmpty || _player.SentPackets.Count > 0);
    }

    [Fact]
    public void GetZoneIdForQueue_MapsAllInstanceQueuesCorrectly()
    {
        Assert.Equal(1069u, BaseController.GetZoneIdForQueue(3001));
        Assert.Equal(833u, BaseController.GetZoneIdForQueue(3002));
        Assert.Equal(1173u, BaseController.GetZoneIdForQueue(3003));
        Assert.Equal(1093u, BaseController.GetZoneIdForQueue(3004));
        Assert.Equal(1051u, BaseController.GetZoneIdForQueue(2821));
        Assert.Equal(1022u, BaseController.GetZoneIdForQueue(2721));
        Assert.Equal(1003u, BaseController.GetZoneIdForQueue(2101));
        Assert.Equal(864u, BaseController.GetZoneIdForQueue(2102));
        Assert.Equal(1155u, BaseController.GetZoneIdForQueue(2121));
        Assert.Equal(1007u, BaseController.GetZoneIdForQueue(2104));
        Assert.Equal(1008u, BaseController.GetZoneIdForQueue(2105));
        Assert.Equal(0u, BaseController.GetZoneIdForQueue(999999));
    }

    [Fact]
    public void JoinSquadLeadersArc_WarpsSquadmateToLeaderZone()
    {
        const ulong squadId = 42;

        // Leader in Operation Miru (1069)
        var leader = new TestPlayer(_shard) { PlayerId = 2001, CharacterId = 3001 };
        var leaderChar = new CharacterEntity(_shard, 2001)
        {
            SquadId = squadId,
            IsSquadLeader = true
        };
        leaderChar.SetControllingPlayer(leader);
        leader.CharacterEntity = leaderChar;
        leader.CurrentZone = DataUtils.GetZone(1069);
        _shard.Clients[(uint)leader.PlayerId] = leader;

        // Squadmate in New Eden (448)
        _player.CharacterEntity!.SquadId = squadId;
        _player.CharacterEntity!.IsSquadLeader = false;
        _player.CurrentZone = DataUtils.GetZone(448);

        var dummyPacket = new GamePacket(default, Array.Empty<byte>());
        _baseController.JoinSquadLeadersArc(_player, _player, _player.CharacterEntity.EntityId, dummyPacket);

        Assert.Equal(1069u, _player.CurrentZone.ID);
    }

    [Fact]
    public void AbortCampaignMission_ClearsActiveMissionState()
    {
        uint missionId = 5001;
        var missions = new Dictionary<uint, Mission>
        {
            [missionId] = new() { Id = missionId, IsAchievement = 0 }
        };
        SDBInterface.SetMissionsForTesting(missions);

        _missionService.ActivateMission(_player, missionId);
        Assert.Equal(missionId, _player.CharacterEntity!.ActiveMissionId);
        Assert.NotNull(_missionService.GetPlayerMission(_player.PlayerId, missionId));

        _missionService.HandleAbortCampaignMission(_player, missionId);

        Assert.Equal(0u, _player.CharacterEntity.ActiveMissionId);
        Assert.Null(_missionService.GetPlayerMission(_player.PlayerId, missionId));
    }

    [Fact]
    public void TitanBossEncounter_ExposesHudTimerView_WithHealthHud()
    {
        var participants = new HashSet<INetworkPlayer> { _player };
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.Baneclaw);
        var encounter = new TitanBossEncounter(_shard, 9500, participants, new System.Numerics.Vector3(0, 0, 10), config);

        Assert.NotNull(encounter.View);
        Assert.IsType<HudTimerView>(encounter.View);

        var hudView = (HudTimerView)encounter.View;
        Assert.NotNull(encounter.BossEntity);
        Assert.Equal(encounter.BossEntity.AeroEntityId, hudView.health_hudProp);

        // Victory resets health_hud to null
        encounter.BossEntity.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.Null(hudView.health_hudProp);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
    }

    [Fact]
    public void ZonesController_ReturnsCompleteInstancesCatalog()
    {
        var controller = new ZonesController();
        var allZones = controller.ZoneSettings() as IEnumerable<ZoneSettings>;
        Assert.NotNull(allZones);
        var zoneList = allZones.ToList();

        // Must contain all operations, raids, and campaign missions
        Assert.True(zoneList.Count >= 11);

        // Miru
        var miru = zoneList.FirstOrDefault(z => z.ZoneId == 1069);
        Assert.NotNull(miru);
        Assert.Equal("mission", miru.Gametype);
        Assert.Equal(5u, miru.MaxPlayersPerTeam);
        Assert.Equal(3, miru.DifficultyLevels.Length);

        // Baneclaw
        var baneclaw = zoneList.FirstOrDefault(z => z.ZoneId == 1051);
        Assert.NotNull(baneclaw);
        Assert.Equal("raid", baneclaw.Gametype);
        Assert.Equal(20u, baneclaw.MaxPlayersPerTeam);

        // Kanaloa
        var kanaloa = zoneList.FirstOrDefault(z => z.ZoneId == 1022);
        Assert.NotNull(kanaloa);
        Assert.Equal("raid", kanaloa.Gametype);
        Assert.Equal(20u, kanaloa.MaxPlayersPerTeam);

        // Filtered endpoints
        var missions = controller.ZoneSettingsByGametype("mission") as IEnumerable<ZoneSettings>;
        Assert.NotNull(missions);
        Assert.All(missions, m => Assert.Equal("mission", m.Gametype));

        var singleZone = controller.ZoneSettingsByZone(1069) as ZoneSettings;
        Assert.NotNull(singleZone);
        Assert.Equal(1069u, singleZone.ZoneId);
    }

    private static GamePacket PackAero<T>(T aeroObj)
        where T : IAero
    {
        var bytes = new byte[aeroObj.GetPackedSize()];
        aeroObj.Pack(bytes);
        return new GamePacket(default, bytes);
    }
}

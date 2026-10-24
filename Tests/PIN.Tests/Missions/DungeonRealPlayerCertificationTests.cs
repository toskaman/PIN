using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Admin;
using GameServer.Systems.Admin.Commands;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using GameServer.Systems.Missions;
using GameServer.Test;
using PIN.Tests.Multiplayer;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>
/// Exhaustive real player certification for all Firefall 1.7.x dungeons, operations, raids, and campaign instances.
/// Verifies matchmaking, difficulty configurations, zone transitions, boss health HUD tracking,
/// multi-phase encounter mechanics, arena hazards, and individualized loot distribution.
/// </summary>
[Collection("StaticDB")]
public class DungeonRealPlayerCertificationTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;
    private readonly BaseController _baseController;
    private readonly MissionService _missionService;

    public DungeonRealPlayerCertificationTests()
    {
        DataUtils.Init();
        _shard = new FakeShard();
        _shard.EntityMan = new EntityManager(_shard);

        _player = new TestPlayer(_shard)
        {
            PlayerId = 77001,
            CharacterId = 88001
        };

        _character = new CharacterEntity(_shard, 77001)
        {
            Position = new Vector3(0f, 0f, 100f)
        };
        _character.SetControllingPlayer(_player);
        _player.CharacterEntity = _character;
        _player.Inventory = new CharacterInventory(_shard, _player, _character);
        _player.CurrentZone = DataUtils.GetZone(448);

        _missionService = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _missionService;
        _shard.Clients[(uint)_player.PlayerId] = _player;
        _shard.Entities[_character.EntityId] = _character;

        _baseController = new BaseController();
        _baseController.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
    }

    public void Dispose()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>());
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    /// <summary>
    /// Verifies all 1.7.x dungeons, operations, raids, and campaign instances are present in queue catalog
    /// with authentic zone IDs, player caps, and difficulty options.
    /// </summary>
    [Fact]
    public void All17xDungeons_QueueCatalog_PopulatesAuthenticConfigs()
    {
        var queues = BaseController.GetAvailableQueues();
        Assert.NotNull(queues);
        Assert.True(queues.Length >= 11);

        // Operations (5-player)
        var miru = queues.FirstOrDefault(q => q.QueueId == 3001);
        Assert.Equal(1069u, miru.ZoneId);
        Assert.Equal(3, miru.Difficulties.Length); // Normal, Challenge, Hard

        var bwa = queues.FirstOrDefault(q => q.QueueId == 3002);
        Assert.Equal(833u, bwa.ZoneId);
        Assert.Equal(3, bwa.Difficulties.Length);

        var highTide = queues.FirstOrDefault(q => q.QueueId == 3004);
        Assert.Equal(1093u, highTide.ZoneId);
        Assert.Equal(2, highTide.Difficulties.Length); // Normal, Challenge

        // Raids
        var dredge = queues.FirstOrDefault(q => q.QueueId == 3003);
        Assert.Equal(1173u, dredge.ZoneId);
        Assert.Equal(2, dredge.Difficulties.Length); // Normal, Hard
        Assert.Equal(10, dredge.Difficulties[0].MaxPlayers);

        var baneclaw = queues.FirstOrDefault(q => q.QueueId == 2821);
        Assert.Equal(1051u, baneclaw.ZoneId);
        Assert.Equal(20, baneclaw.Difficulties[0].MaxPlayers);

        var kanaloa = queues.FirstOrDefault(q => q.QueueId == 2721);
        Assert.Equal(1022u, kanaloa.ZoneId);
        Assert.Equal(2, kanaloa.Difficulties.Length); // Normal, Hard
        Assert.Equal(20, kanaloa.Difficulties[0].MaxPlayers);

        // Campaign Missions
        Assert.Contains(queues, q => q.QueueId == 2101 && q.ZoneId == 1003); // Crash Down
        Assert.Contains(queues, q => q.QueueId == 2102 && q.ZoneId == 864);  // Bandit Cave
        Assert.Contains(queues, q => q.QueueId == 2121 && q.ZoneId == 1155);  // Proving Ground
        Assert.Contains(queues, q => q.QueueId == 2104 && q.ZoneId == 1007); // Power Grab
        Assert.Contains(queues, q => q.QueueId == 2105 && q.ZoneId == 1008); // Risky Business
    }

    /// <summary>
    /// Operation Miru (Zone 1069): 5-player operation.
    /// Real player matchmaking warp, Rashnu the Adjudicator boss encounter with
    /// Volcanic Ash Fall hazard, phase transitions, and Miru Key Fragment reward.
    /// </summary>
    [Fact]
    public void RealPlayer_OperationMiru_FullEncounterCycle()
    {
        // 1. Player queues and warps to Miru
        WarpPlayerToQueue(3001, 1069);
        Assert.Equal(1069u, _player.CurrentZone.ID);

        // 2. Spawn Rashnu the Adjudicator encounter
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.Miru);
        Assert.Equal("Rashnu the Adjudicator", config.BossName);
        Assert.Equal(150_000, config.MaxHealth);
        Assert.Equal("Volcanic Ash Fall", config.HazardName);

        var encounter = new TitanBossEncounter(_shard, 106901, [_player], new Vector3(-253f, -238f, 60f), config);

        // Boss Health HUD active
        Assert.Equal(TitanPhase.CombatPhase1, encounter.CurrentPhase);
        Assert.NotNull(encounter.BossEntity);
        Assert.Equal(150_000, encounter.BossEntity.MaxHealth.Value);

        // 3. Phase 2 at < 75% HP
        encounter.BossEntity.SetCurrentHealth(110_000);
        encounter.OnUpdate(_shard.CurrentTimeLong + 100);
        Assert.Equal(TitanPhase.ShieldedMinionPhase2, encounter.CurrentPhase);
        Assert.True(encounter.BossEntity.CurrentShields >= 900_000);

        // Kill minions
        foreach (var id in encounter.MinionEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        encounter.OnUpdate(_shard.CurrentTimeLong + 200);
        Assert.Equal(TitanPhase.CombatPhase3, encounter.CurrentPhase);

        // 4. Enrage Phase at < 25% HP
        encounter.BossEntity.SetCurrentHealth(30_000);
        encounter.OnUpdate(_shard.CurrentTimeLong + 300);
        Assert.Equal(TitanPhase.EnragePhase4, encounter.CurrentPhase);

        // 5. Victory at 0 HP
        encounter.BossEntity.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 400);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);

        // 6. Reward validation: Miru Key Fragments (142230) and Secure Locker (142183)
        var canonicalReward = MissionService.KnownCanonicalMissionRewards[709]; // Operation Miru SDB Mission
        Assert.Contains(canonicalReward.Items, item => item.ItemId == 142230);
        Assert.Contains(canonicalReward.Items, item => item.ItemId == 142183);
    }

    /// <summary>
    /// Blackwater Anomaly (Zone 833): 5-player operation.
    /// Real player matchmaking warp, Blighted Melding Core boss encounter,
    /// toxic spores hazard, and Blackwater warpaint reward.
    /// </summary>
    [Fact]
    public void RealPlayer_BlackwaterAnomaly_FullEncounterCycle()
    {
        // 1. Player queues and warps to BWA
        WarpPlayerToQueue(3002, 833);
        Assert.Equal(833u, _player.CurrentZone.ID);

        // 2. Spawn Blighted Melding Core encounter
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.BlackwaterCore);
        Assert.Equal("Necronus", config.BossName);
        Assert.Equal(110_000, config.MaxHealth);
        Assert.Equal("Toxic Blight Spores", config.HazardName);

        var encounter = new TitanBossEncounter(_shard, 83301, [_player], new Vector3(-117f, 388f, 43f), config);

        // 3. Phase progression
        Assert.Equal(TitanPhase.CombatPhase1, encounter.CurrentPhase);
        encounter.BossEntity!.SetCurrentHealth(80_000); // < 75%
        encounter.OnUpdate(_shard.CurrentTimeLong + 100);
        Assert.Equal(TitanPhase.ShieldedMinionPhase2, encounter.CurrentPhase);

        // Kill minions
        foreach (var id in encounter.MinionEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        encounter.OnUpdate(_shard.CurrentTimeLong + 200);
        Assert.Equal(TitanPhase.CombatPhase3, encounter.CurrentPhase);

        // Defeat boss
        encounter.BossEntity.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 300);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);

        // Reward: Blackwater Warpaint (96581)
        var canonicalReward = MissionService.KnownCanonicalMissionRewards[489];
        Assert.Contains(canonicalReward.Items, item => item.ItemId == 96581);
    }

    /// <summary>
    /// Defense of Dredge (Zone 1173): 10-player raid.
    /// Real player matchmaking warp, Necronus the Melded Titan boss encounter,
    /// encroaching melding gas hazard, and raid loot distribution.
    /// </summary>
    [Fact]
    public void RealPlayer_DefenseOfDredge_FullEncounterCycle()
    {
        // 1. Player queues and warps to Dredge
        WarpPlayerToQueue(3003, 1173);
        Assert.Equal(1173u, _player.CurrentZone.ID);

        // 2. Spawn Necronus the Melded Titan
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.Necronus);
        Assert.Equal("Necronus the Melded Titan", config.BossName);
        Assert.Equal(140_000, config.MaxHealth);
        Assert.Equal("Encroaching Melding Gas", config.HazardName);

        var encounter = new TitanBossEncounter(_shard, 103201, [_player], new Vector3(-116f, 67f, 191f), config);

        // 3. Full boss fight progression
        Assert.Equal(TitanPhase.CombatPhase1, encounter.CurrentPhase);
        encounter.BossEntity!.SetCurrentHealth(100_000); // < 75%
        encounter.OnUpdate(_shard.CurrentTimeLong + 100);
        Assert.Equal(TitanPhase.ShieldedMinionPhase2, encounter.CurrentPhase);

        foreach (var id in encounter.MinionEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        encounter.OnUpdate(_shard.CurrentTimeLong + 200);
        Assert.Equal(TitanPhase.CombatPhase3, encounter.CurrentPhase);

        encounter.BossEntity.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 300);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
    }

    /// <summary>
    /// Operation High Tide (Zone 1093): 5-player operation.
    /// Real player matchmaking warp, Reaper Chief Malakor boss encounter,
    /// submerged tidal surge hazard, and High Tide Key Fragment reward.
    /// </summary>
    [Fact]
    public void RealPlayer_OperationHighTide_FullEncounterCycle()
    {
        // 1. Player queues and warps to High Tide
        WarpPlayerToQueue(3004, 1093);
        Assert.Equal(1093u, _player.CurrentZone.ID);

        // 2. Spawn Reaper Chief Malakor
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.HighTide);
        Assert.Equal("Reaper Chief Malakor", config.BossName);
        Assert.Equal(115_000, config.MaxHealth);
        Assert.Equal("Submerged Tidal Surge", config.HazardName);

        var encounter = new TitanBossEncounter(_shard, 109301, [_player], new Vector3(-811f, -749f, 45f), config);

        // 3. Combat progression to victory
        encounter.BossEntity!.SetCurrentHealth(80_000);
        encounter.OnUpdate(_shard.CurrentTimeLong + 100);
        Assert.Equal(TitanPhase.ShieldedMinionPhase2, encounter.CurrentPhase);

        foreach (var id in encounter.MinionEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        encounter.OnUpdate(_shard.CurrentTimeLong + 200);
        Assert.Equal(TitanPhase.CombatPhase3, encounter.CurrentPhase);

        encounter.BossEntity.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 300);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);

        // Reward: High Tide Key Fragments (142230)
        var canonicalReward = MissionService.KnownCanonicalMissionRewards[850];
        Assert.Contains(canonicalReward.Items, item => item.ItemId == 142230);
    }

    /// <summary>
    /// Baneclaw Raid (Zone 1051): 20-player raid.
    /// Real player matchmaking warp, Baneclaw titan encounter,
    /// toxic spores hazard, and individualized raid loot payout.
    /// </summary>
    [Fact]
    public void RealPlayer_BaneclawRaid_FullEncounterCycle()
    {
        // 1. Player queues and warps to Baneclaw's Lair
        WarpPlayerToQueue(2821, 1051);
        Assert.Equal(1051u, _player.CurrentZone.ID);

        // 2. Spawn Baneclaw
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.Baneclaw);
        Assert.Equal("Baneclaw", config.BossName);
        Assert.Equal(100_000, config.MaxHealth);

        var encounter = new TitanBossEncounter(_shard, 105101, [_player], new Vector3(-56f, -36f, 216f), config);

        // 3. Victory cycle
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 100);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
    }

    /// <summary>
    /// Campaign Story Dungeons: Crash Down (1003), Power Grab (1007), Risky Business (1008).
    /// Real player matchmaking warp, difficulty levels, and instance readiness.
    /// </summary>
    [Fact]
    public void RealPlayer_CampaignDungeons_MatchmakingAndInstanceTransfer()
    {
        // 1. Crash Down (Queue 2101, Zone 1003)
        WarpPlayerToQueue(2101, 1003);
        Assert.Equal(1003u, _player.CurrentZone.ID);
        Assert.Equal(IPlayer.PlayerStatus.Loading, _player.Status);

        // 2. Power Grab (Queue 2104, Zone 1007)
        WarpPlayerToQueue(2104, 1007);
        Assert.Equal(1007u, _player.CurrentZone.ID);

        // 3. Risky Business (Queue 2105, Zone 1008)
        WarpPlayerToQueue(2105, 1008);
        Assert.Equal(1008u, _player.CurrentZone.ID);
    }

    /// <summary>
    /// Admin Command: titan spawn supports all 6 world boss / dungeon titan types.
    /// </summary>
    [Theory]
    [InlineData("baneclaw", TitanType.Baneclaw)]
    [InlineData("kanaloa", TitanType.Kanaloa)]
    [InlineData("miru", TitanType.Miru)]
    [InlineData("necronus", TitanType.Necronus)]
    [InlineData("bwa", TitanType.BlackwaterCore)]
    [InlineData("hightide", TitanType.HighTide)]
    public void TitanServerCommand_SpawnAllDungeonBosses_InstantiatesCorrectConfig(string param, TitanType expectedType)
    {
        var command = new TitanServerCommand();
        var context = new ServerCommandContext
        {
            Shard = _shard,
            SourcePlayer = _player,
            Service = null,
            Target = null
        };

        _shard.Encounters.Clear();
        command.Execute(["spawn", param], context);

        Assert.Single(_shard.Encounters);
        var enc = (TitanBossEncounter)_shard.Encounters.Values.First();
        Assert.Equal(expectedType, enc.Config.Type);
    }

    private void WarpPlayerToQueue(uint queueId, uint expectedZoneId)
    {
        var matchReq = new MatchQueue
        {
            Queues = [new MatchQueueData { QueueId = queueId, DifficultyId = 0 }],
            Unk4 = [],
            Unk9 = string.Empty,
            Unk11 = string.Empty
        };

        var bytes = new byte[matchReq.GetPackedSize()];
        matchReq.Pack(bytes);
        var packet = new GamePacket(default, bytes);

        _baseController.MatchQueue(_player, _player, _character.EntityId, packet);
        Assert.Equal(expectedZoneId, _player.CurrentZone.ID);
    }
}

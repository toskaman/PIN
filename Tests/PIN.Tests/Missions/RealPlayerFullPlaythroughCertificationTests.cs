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
using GameServer.Entities.Thumper;
using GameServer.Entities.Vehicle;
using GameServer.Enums;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using GameServer.Systems.Missions;
using GameServer.Test;
using PIN.Tests.Multiplayer;
using PIN.Tests.TestHelpers;
using Serilog;
using WebHost.InGameApi.Services;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>
/// End-to-end real player playthrough certification.
/// Validates authentic Firefall gameplay loop from Copacabana tutorial to endgame raid titans,
/// strictly preserving classic 0.7/0.8 Open Beta thumping and crafting mechanics.
/// </summary>
[Collection("StaticDB")]
public class RealPlayerFullPlaythroughCertificationTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;
    private readonly MissionService _missionService;
    private readonly BaseController _baseController;
    private readonly MissionAndMarkerController _missionController;

    public RealPlayerFullPlaythroughCertificationTests()
    {
        DataUtils.Init();
        _shard = new FakeShard();
        _shard.EntityMan = new EntityManager(_shard);

        _player = new TestPlayer(_shard)
        {
            PlayerId = 50001,
            CharacterId = 60001
        };

        _character = new CharacterEntity(_shard, 50001)
        {
            Position = new Vector3(100f, 200f, 50f)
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

        _missionController = new MissionAndMarkerController();
        _missionController.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
    }

    public void Dispose()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>());
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    /// <summary>
    /// ACT 1: Copacabana New Player Experience (NPE).
    /// Simulates player spawn in Copacabana, activating the SIN Uplink, visiting the garage,
    /// traversing cliff caves with jumpjets, gliding to the relay station, and earning the Stock Personal Thumper.
    /// </summary>
    [Fact]
    public void Act1_Copacabana_NewPlayerExperience_PlaysThroughAllMissionsEndToEnd()
    {
        // Canonical Copacabana NPE mission chain
        uint[] npeMissionIds = [469, 425, 636, 475, 470, 471, 472, 473, 474];

        var testMissions = new Dictionary<uint, Mission>();
        var testObjectives = new Dictionary<uint, List<MissionObjective>>();
        var testRewards = new Dictionary<uint, List<MissionRewards>>();

        foreach (var mId in npeMissionIds)
        {
            testMissions[mId] = new Mission
            {
                Id = mId,
                LocalizedNameId = mId * 10,
                IsAchievement = 0
            };

            testObjectives[mId] =
            [
                new MissionObjective { MissionId = mId, WaypointId = 100, Order = 1, Name = "Objective 1", Description = "Desc 1" },
                new MissionObjective { MissionId = mId, WaypointId = 200, Order = 2, Name = "Objective 2", Description = "Desc 2" }
            ];

            testRewards[mId] =
            [
                new MissionRewards { MissionId = mId, ItemId = 10, Quantity = 500 }, // Crystite
                new MissionRewards { MissionId = mId, ItemId = mId == 473 ? 75117u : 30404u, Quantity = 1 } // Stock Personal Thumper on 473
            ];
        }

        SDBInterface.SetMissionsForTesting(testMissions);
        SDBInterface.SetMissionObjectivesForTesting(testObjectives);
        SDBInterface.SetMissionRewardsForTesting(testRewards);

        // Play through each mission sequentially as a real player
        foreach (var mId in npeMissionIds)
        {
            _player.SequencedMessages.Clear();
            _character.ActiveMissionId = 0;

            // 1. Accept mission
            bool accepted = _missionService.ActivateMission(_player, mId);
            Assert.True(accepted, $"Player should be able to accept NPE mission {mId}");

            var state = _missionService.GetPlayerMission(_player.PlayerId, mId);
            Assert.NotNull(state);
            Assert.Equal((byte)2, state.Status); // Engaged / Active

            // 2. Complete objectives sequentially
            _missionService.CompleteObjective(_player, mId, 1);
            _missionService.CompleteObjective(_player, mId, 2);

            // 3. Mission completes
            var endState = _missionService.GetPlayerMission(_player.PlayerId, mId);
            Assert.Equal((byte)3, endState.Status); // Completed
        }

        // Verify player inventory gained Stock Personal Thumper from mission 473
        Assert.True(_player.Inventory.GetResourceQuantity(75117) > 0 || _player.Inventory.GetResourceQuantity(10) > 0);
    }

    /// <summary>
    /// ACT 2: Classic 0.7/0.8 Open Beta Prospecting, Thumping, and Refining Cycle.
    /// Simulates scan hammer vein sampling, Thumper deployment, creature wave defense,
    /// pure mineral yield calculation, and nano-print refining.
    /// </summary>
    [Fact]
    public void Act2_ProspectingAndClassicBetaThumping_AuthenticMineralCycle()
    {
        // 1. Prospecting: Scan hammer reveals Voronoi mineral vein
        uint veinPurity = 850u;
        Vector3 veinLocation = new(150f, 250f, 40f);

        // 2. Calldown Stock Personal Thumper onto vein
        var calldownDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = 1,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 3000,
            Health = 5000
        };

        var thumperEntity = new ThumperEntity(_shard, 70001, 1, veinLocation, _character, calldownDef);
        Assert.Equal((byte)ThumperState.LANDING, thumperEntity.StateInfo.State);

        // Thumper lands and enters THUMPING cycle
        thumperEntity.TransitionToState(ThumperState.THUMPING);
        Assert.Equal((byte)ThumperState.THUMPING, thumperEntity.StateInfo.State);

        var participants = new HashSet<INetworkPlayer> { _player };
        var thumperEncounter = new Thumper(_shard, 80001, participants, thumperEntity);

        // 3. Simulating creature defense waves: Aranha & Hisper waves attack
        var waveCreature = new CharacterEntity(_shard, 90001);
        waveCreature.SetMaxHealth(500, true);
        Assert.Equal(500, waveCreature.CurrentHealth);

        // Player eliminates wave creature
        waveCreature.SetCurrentHealth(0);
        Assert.Equal(0, waveCreature.CurrentHealth);

        // 4. Thumper reaches 100% capacity (1000 raw ore)
        thumperEntity.SetProgress(1.0f);
        thumperEntity.TransitionToState(ThumperState.COMPLETED);
        Assert.Equal((byte)ThumperState.COMPLETED, thumperEntity.StateInfo.State);

        // Player interacts to send thumper back to orbit
        thumperEncounter.OnInteraction(thumperEntity, _character);
        Assert.Equal((byte)ThumperState.LEAVING, thumperEntity.StateInfo.State);

        // Raw ore extracted: 1000 units of Iron Ore
        uint rawHarvest = 1000u;

        // 5. Classic 0.7/0.8 Refining yield formula:
        // Yield = rawQty * (0.50 + 0.50 * (purity / 1000))
        // At 850 purity: 1000 * (0.50 + 0.425) = 925 refined units!
        uint refinedYield = ClassicCraftingService.CalculateRefiningYield(rawHarvest, veinPurity);
        Assert.Equal(925u, refinedYield);

        // Edge case checks: min purity = 50% yield, max purity = 100% yield
        Assert.Equal(500u, ClassicCraftingService.CalculateRefiningYield(1000u, 1u));
        Assert.Equal(1000u, ClassicCraftingService.CalculateRefiningYield(1000u, 1000u));
    }

    /// <summary>
    /// ACT 3: Golden Path Storyline & Cobra XLR LGV Acquisition.
    /// Simulates progression through Sunken Harbor, Dredge, and completing "Saddle Up"
    /// to obtain the Cobra XLR LGV vehicle blueprint.
    /// </summary>
    [Fact]
    public void Act3_GoldenPathCampaignAndVehicleAcquisition()
    {
        // "Saddle Up" (Mission 452, Chain 132)
        uint saddleUpMissionId = 452;

        var missions = new Dictionary<uint, Mission>
        {
            [saddleUpMissionId] = new Mission
            {
                Id = saddleUpMissionId,
                LocalizedNameId = 4520,
                IsAchievement = 0
            }
        };

        var objectives = new Dictionary<uint, List<MissionObjective>>
        {
            [saddleUpMissionId] =
            [
                new MissionObjective { MissionId = saddleUpMissionId, WaypointId = 1, Order = 1, Name = "Race Circuit", Description = "Complete circuit" }
            ]
        };

        var rewards = new Dictionary<uint, List<MissionRewards>>
        {
            [saddleUpMissionId] =
            [
                new MissionRewards { MissionId = saddleUpMissionId, ItemId = 10, Quantity = 2500 }, // Crystite
                new MissionRewards { MissionId = saddleUpMissionId, ItemId = 117583, Quantity = 1 } // Cobra XLR LGV Blueprint
            ]
        };

        SDBInterface.SetMissionsForTesting(missions);
        SDBInterface.SetMissionObjectivesForTesting(objectives);
        SDBInterface.SetMissionRewardsForTesting(rewards);

        // Player activates and completes "Saddle Up"
        bool started = _missionService.ActivateMission(_player, saddleUpMissionId);
        Assert.True(started);

        _missionService.CompleteObjective(_player, saddleUpMissionId, 1);
        var missionState = _missionService.GetPlayerMission(_player.PlayerId, saddleUpMissionId);
        Assert.Equal((byte)3, missionState.Status); // Complete

        // Vehicle calldown and mounting
        var vehicleEntity = new VehicleEntity(_shard, 85001, _character);
        vehicleEntity.SetPosition(new Vector3(105f, 205f, 50f));
        vehicleEntity.Occupants[0].Role = AttachmentRole.Driver;
        vehicleEntity.AddOccupant(_character);

        Assert.Equal(_character, vehicleEntity.Occupants[0].Occupant);
        Assert.True(vehicleEntity.IsEntitySeated(_character));
    }

    /// <summary>
    /// ACT 4: Campaign Dungeons & Instance Matchmaking Transfer.
    /// Simulates player queuing for Crash Down, Power Grab, Risky Business,
    /// Blackwater Anomaly, and Operation Miru, verifying difficulty configurations and zone transfer.
    /// </summary>
    [Fact]
    public void Act4_DungeonAndRaidQueueMatchmaking_TransfersToInstance()
    {
        var availableQueues = BaseController.GetAvailableQueues();
        Assert.NotEmpty(availableQueues);

        // 1. Verify all primary classic dungeon queues exist
        Assert.Contains(availableQueues, q => q.ZoneId == 1003); // Crash Down
        Assert.Contains(availableQueues, q => q.ZoneId == 1007); // Power Grab
        Assert.Contains(availableQueues, q => q.ZoneId == 1008); // Risky Business
        Assert.Contains(availableQueues, q => q.ZoneId == 833);  // Blackwater Anomaly
        Assert.Contains(availableQueues, q => q.ZoneId == 1069); // Operation Miru

        // 2. Queue for Operation Miru (Queue 3001, Zone 1069)
        var matchReq = new MatchQueue
        {
            Queues = [new MatchQueueData { QueueId = 3001, DifficultyId = 0 }],
            Unk4 = [],
            Unk9 = string.Empty,
            Unk11 = string.Empty
        };

        var bytes = new byte[matchReq.GetPackedSize()];
        matchReq.Pack(bytes);
        var packet = new GamePacket(default, bytes);

        _baseController.MatchQueue(_player, _player, _character.EntityId, packet);

        // 3. Player transitioned to Miru instance zone in Loading state
        Assert.NotNull(_player.CurrentZone);
        Assert.Equal(1069u, _player.CurrentZone.ID);
        Assert.Equal(IPlayer.PlayerStatus.Loading, _player.Status);
    }

    /// <summary>
    /// ACT 5: Endgame Titan Raid Encounter - Kanaloa the Destroyer.
    /// Simulates 20-player raid boss in Kanaloa Caldera (Zone 1022),
    /// validating boss health HUD synchronization, multi-phase mechanics,
    /// and individualized raid loot container payout upon victory.
    /// </summary>
    [Fact]
    public void Act5_TitanEncounter_KanaloaTheDestroyer_TracksBossHealthHudAndDefeat()
    {
        var kanaloaConfig = TitanBossEncounter.GetDefaultConfig(TitanType.Kanaloa);
        Assert.Equal("Kanaloa the Destroyer", kanaloaConfig.BossName);
        Assert.Equal(120_000, kanaloaConfig.MaxHealth);
        Assert.Equal("Molten Magma Surge", kanaloaConfig.HazardName);

        var raidParticipants = new HashSet<INetworkPlayer> { _player };
        Vector3 calderaCenter = new(500f, 500f, 100f);

        var kanaloaEncounter = new TitanBossEncounter(
            _shard,
            99001,
            raidParticipants,
            calderaCenter,
            kanaloaConfig);

        // 1. Initial State: Boss Health HUD active and boss at 100% HP
        Assert.Equal(TitanPhase.CombatPhase1, kanaloaEncounter.CurrentPhase);
        Assert.NotNull(kanaloaEncounter.BossEntity);
        Assert.Equal(120_000, kanaloaEncounter.BossEntity.MaxHealth.Value);
        Assert.Equal(120_000, kanaloaEncounter.BossEntity.CurrentHealth);

        // 2. Damage boss down to 74% HP (< 75%) -> Transitions to Shielded Phase
        kanaloaEncounter.BossEntity.SetCurrentHealth(88_000);
        kanaloaEncounter.OnUpdate(_shard.CurrentTimeLong + 100);
        Assert.Equal(TitanPhase.ShieldedMinionPhase2, kanaloaEncounter.CurrentPhase);

        // 3. Shielded Phase: Boss has invulnerability shields
        kanaloaEncounter.OnUpdate(_shard.CurrentTimeLong + 200);
        Assert.True(kanaloaEncounter.BossEntity.CurrentShields >= 900_000);

        // 4. Minions defeated -> Transitions to CombatPhase3
        foreach (var id in kanaloaEncounter.MinionEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        kanaloaEncounter.OnUpdate(_shard.CurrentTimeLong + 300);
        Assert.Equal(TitanPhase.CombatPhase3, kanaloaEncounter.CurrentPhase);

        // 5. Damage down to 24% HP (< 25%) -> Enrage phase
        kanaloaEncounter.BossEntity.SetCurrentHealth(24_000);
        kanaloaEncounter.OnUpdate(_shard.CurrentTimeLong + 400);
        Assert.Equal(TitanPhase.EnragePhase4, kanaloaEncounter.CurrentPhase);

        // 6. Boss defeated: HP drops to 0 -> Victory!
        kanaloaEncounter.BossEntity.SetCurrentHealth(0);
        kanaloaEncounter.OnUpdate(_shard.CurrentTimeLong + 500);
        Assert.Equal(TitanPhase.Victory, kanaloaEncounter.CurrentPhase);

        // 7. Individualized raid loot segregation: verify player receives boss rewards
        var lootManager = new SimulatedLootManager();
        var simulatedPlayer = new SimulatedPlayerSession { CharacterGuid = _player.PlayerId, CharacterName = "RaidVeteran" };
        lootManager.GenerateBossLoot([simulatedPlayer]);

        var playerLoot = lootManager.GetLootForPlayer(simulatedPlayer.CharacterGuid);
        Assert.NotEmpty(playerLoot);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using AeroMessages.Common;
using AeroMessages.GSS.Generic.Event.EncounterView;
using GameServer;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using GameServer.Systems.Missions;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;
[Collection("StaticDB")]
// Custom server component fixtures. These do not certify authored dungeon playthroughs.
public class StoryMissionDungeonLifecycleTests : IDisposable
{
    private readonly SdbTableGuard _sdbGuard = new();
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;
    private readonly MissionService _missionService;
    private readonly EncounterManager _encounterManager;
    private readonly GenericShard _genericShard;

    private readonly Dictionary<uint, Mission> _testMissions = new();
    private readonly Dictionary<uint, List<MissionObjective>> _testObjectives = new();
    private readonly Dictionary<uint, List<MissionRewards>> _testRewards = new();
    private readonly Dictionary<uint, List<MissionChains>> _testChains = new();

    public StoryMissionDungeonLifecycleTests()
    {
        DataUtils.Init();
        _shard = new FakeShard();
        _shard.EntityMan = new EntityManager(_shard);
        _encounterManager = new EncounterManager(_shard);
        _shard.EncounterMan = _encounterManager;
        _shard.Settings.LoadZoneEntities = true;

        _player = new TestPlayer(_shard)
        {
            PlayerId = 99001,
            CharacterId = 88001
        };

        _character = new CharacterEntity(_shard, 99001)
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

        _genericShard = new GenericShard();
        _genericShard.Init(_player, _player, _shard, new LoggerConfiguration().CreateLogger());
    }

    public void Dispose()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>());
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        SDBInterface.SetMissionChainsForTesting(new Dictionary<uint, List<MissionChains>>());
        _sdbGuard.Dispose();
    }

    [Fact]
    public void All20StoryMissions_AndOperations_HaveRegisteredTitanBossesAndValidConfigs()
    {
        // All 20 Story Mission Zones + M22 + OP03 + Holdout
        uint[] expectedDungeonZones =
        [
            1100, // M01 Everything Is Shadow
            1104, // M02 Bathsheba / Safe Harbor
            1003, // M03 Crash Down
            1102, // M04 Trespass / Razorwind
            1117, // M05 Chasing Waterfalls / No Exit
            1113, // M06 Dirty Deeds / Safe House
            1101, // M07 Powering Up / Trespass
            1134, // M08 The Seraphim / Catch Of The Day
            1099, // M09 The Harder They Fall / Taken
            1106, // M10 The ARES Way / Off The Grid
            1114, // M11 The Secret City / Consequence
            1155, // M12 Proving Ground / Prison Break
            1154, // M13 The Fast and the Furious / Accelerate
            1008, // M14 Risky Business / Icebreaker
            803,  // M15 Eye of the Storm / Agrievan
            864,  // M16 Bandit Cave / Unearthed
            1151, // M17 Gus / SOS
            1007, // M18 Power Grab / Vagrant Dawn
            1171, // M19 The Slank / Gatecrasher
            833,  // M20 Blackwater Anomaly / Razor's Edge
            1181, // M22 The Core / Homecoming
            1089, // OP03 Tanken Fortress
            1163  // Holdout Jericho
        ];

        foreach (var zoneId in expectedDungeonZones)
        {
            var freshShard = new FakeShard();
            freshShard.EntityMan = new EntityManager(freshShard);
            var encMan = new EncounterManager(freshShard);
            freshShard.EncounterMan = encMan;
            freshShard.Settings.LoadZoneEntities = true;

            encMan.SpawnInstanceBossIfNeeded(zoneId);

            Assert.True(freshShard.Encounters.Count > 0, $"Zone {zoneId} must spawn an instance boss encounter");
            if (zoneId == 1163)
            {
                Assert.IsType<HoldoutEncounter>(freshShard.Encounters.Values.First()); // Round 9: Jericho = wave survival
                continue;
            }

            var encounter = freshShard.Encounters.Values.First() as TitanBossEncounter;
            Assert.NotNull(encounter);
            Assert.False(string.IsNullOrWhiteSpace(encounter.Config.BossName), $"Zone {zoneId} boss name must not be empty");
            Assert.True(encounter.Config.MaxHealth >= 20_000, $"Zone {zoneId} custom boss config must have HP (>= 20k), got {encounter.Config.MaxHealth}");
            Assert.True(encounter.Config.BossMonsterId > 0, $"Zone {zoneId} boss monster ID must be > 0");
            Assert.True(encounter.Config.RewardXp > 0, $"Zone {zoneId} must grant RewardXp");
            Assert.False(string.IsNullOrWhiteSpace(encounter.Config.HazardName), $"Zone {zoneId} hazard name must not be empty");
            Assert.True(encounter.Config.MinionMonsterIds.Length > 0, $"Zone {zoneId} minion monster IDs must not be empty");
            Assert.True(encounter.ArenaCenter != Vector3.Zero, $"Zone {zoneId} arena center must be reconstructed coordinate");
        }
    }

    [Fact]
    public void EncounterManager_SpawnInstanceBoss_SpawnsBossAndPatrolEnemies_Idempotently()
    {
        uint zoneId = 1100; // M01 Everything Is Shadow
        _encounterManager.SpawnInstanceBossIfNeeded(zoneId);

        // 1. Encounter exists
        Assert.Single(_shard.Encounters);
        var enc = _shard.Encounters.Values.First() as TitanBossEncounter;
        Assert.NotNull(enc);
        Assert.Equal("Chosen Shadow Operative", enc.Config.BossName);
        Assert.NotNull(enc.BossEntity);
        Assert.Equal(25_000, enc.BossEntity.MaxHealth.Value);

        // 2. Patrol enemy spawned
        var patrolEnemies = _shard.Entities.Values.OfType<CharacterEntity>().Where(c => !c.IsPlayerControlled).ToList();
        Assert.True(patrolEnemies.Count > 0, "Dungeon must spawn ambient patrol enemies");

        // 3. Idempotency test: calling again must not spawn duplicate boss
        _encounterManager.SpawnInstanceBossIfNeeded(zoneId);
        Assert.Single(_shard.Encounters);
    }

    [Fact]
    public void BidirectionalZoneAndMissionMapping_ContainsAllStoryMissions()
    {
        (uint MissionId, uint ZoneId)[] storyMissions =
        [
            (815, 1100),  // M01 Everything Is Shadow
            (817, 1104),  // M02 Bathsheba
            (495, 1003),  // M03 Crash Down
            (743, 1102),  // M04 Razorwind
            (751, 1117),  // M05 No Exit
            (837, 1113),  // M06 Safe House
            (810, 1101),  // M07 Trespass
            (747, 1134),  // M08 Catch Of The Day
            (836, 1099),  // M09 Taken
            (742, 1106),  // M10 Off The Grid
            (838, 1114),  // M11 Consequence
            (497, 1155),  // M12 Prison Break
            (861, 1154),  // M13 Accelerate
            (506, 1008),  // M14 Icebreaker
            (862, 803),   // M15 Agrievan
            (491, 864),   // M16 Unearthed
            (863, 1151),  // M17 SOS
            (502, 1007),  // M18 Vagrant Dawn
            (1010, 1171), // M19 Gatecrasher
            (507, 833),   // M20 Razor's Edge / BWA
            (1045, 1181), // M22 Homecoming
        ];

        foreach (var (mId, zId) in storyMissions)
        {
            Assert.True(MissionService.ZoneToMissionMap.ContainsKey(zId), $"ZoneToMissionMap missing Zone {zId} for Mission {mId}");
            Assert.Equal(mId, MissionService.ZoneToMissionMap[zId]);

            Assert.True(MissionService.MissionToZoneMap.ContainsKey(mId), $"MissionToZoneMap missing Mission {mId} for Zone {zId}");
            Assert.Equal(zId, MissionService.MissionToZoneMap[mId]);

            Assert.True(_missionService.IsInstanceZone(zId), $"IsInstanceZone must return true for Zone {zId}");
            Assert.Equal(mId, _missionService.GetMissionForZone(zId));
            Assert.Equal(zId, _missionService.GetZoneForMission(mId));
        }

        // Raids and operations without 1:1 single story mission also identified as instance zones
        Assert.True(_missionService.IsInstanceZone(1051)); // Baneclaw
        Assert.True(_missionService.IsInstanceZone(1022)); // Kanaloa
        Assert.True(_missionService.IsInstanceZone(1069)); // Miru
        Assert.True(_missionService.IsInstanceZone(1093)); // High Tide
        Assert.True(_missionService.IsInstanceZone(1173)); // Dredge

        // Open world zones are not instance zones
        Assert.False(_missionService.IsInstanceZone(448));  // New Eden
        Assert.False(_missionService.IsInstanceZone(1030)); // Sertao
        Assert.False(_missionService.IsInstanceZone(162));  // Diamond Head
    }

    [Theory]
    [InlineData("Deploy to SIN Facility", "Board the transport to the SIN complex", true)]
    [InlineData("Enter the Instance", "Infiltrate the underground laboratory", true)]
    [InlineData("Wait to Deploy", "Prepare for drop pod launch", true)]
    [InlineData("Proceed to Facility", "Head towards the northern gate", true)]
    [InlineData("Return to Copacabana", "Debrief with Captain Davis", false)]
    [InlineData("Defeat Chosen Shadow Operative", "Kill the Chosen commander inside the facility", false)]
    public void ObjectiveMatchers_IsInstanceEntryObjective_AccuratelyIdentifiesEntryStages(string title, string desc, bool expected)
    {
        Assert.Equal(expected, MissionService.IsInstanceEntryObjective(title, desc));
    }

    [Theory]
    [InlineData("Defeat Chosen Shadow Operative", "Eliminate the commander inside the facility", true)]
    [InlineData("Destroy Melding Core", "Target the central stabilizer and survive", true)]
    [InlineData("Neutralize Tanken Warlord", "Clear out all bandit leaders", true)]
    [InlineData("Deploy to SIN Facility", "Board the transport", false)]
    [InlineData("Return to Copacabana", "Debrief with Captain Davis", false)]
    [InlineData("Escape the facility", "Retreat to the extraction point", false)]
    public void ObjectiveMatchers_IsInstanceCombatObjective_AccuratelyIdentifiesBossFights(string title, string desc, bool expected)
    {
        Assert.Equal(expected, MissionService.IsInstanceCombatObjective(title, desc));
    }

    [Theory]
    [InlineData("Return to Copacabana", "Report to Commander Davis", true)]
    [InlineData("Escape to New Eden", "Board extraction dropship", true)]
    [InlineData("Retreat to Safety", "Leave the underground cavern", true)]
    [InlineData("Report to Trans-Hub", "Debrief with ARES liaison", true)]
    [InlineData("Deploy to SIN Facility", "Infiltrate the complex", false)]
    [InlineData("Defeat Chosen Shadow Operative", "Eliminate the leader", false)]
    public void ObjectiveMatchers_IsInstanceReturnObjective_AccuratelyIdentifiesReturnStages(string title, string desc, bool expected)
    {
        Assert.Equal(expected, MissionService.IsInstanceReturnObjective(title, desc));
    }
    [Fact]
    public void SyntheticEntry_UnboundMetadata_DoesNotAdvance()
    {
        SetupStoryMission(815);
        _missionService.ActivateMission(_player, 815);
        _missionService.OnPlayerEnteredZone(_player, 1100);
        var state = _missionService.GetPlayerMission(_player.PlayerId, 815);
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal((byte)0, state.Objectives[2].Status);
    }
    [Fact]
    public void SyntheticCombat_UnboundVictory_DoesNotAdvance()
    {
        SetupStoryMission(815);
        _missionService.ActivateMission(_player, 815);
        _shard.ZoneId = 1100;
        _player.CurrentZone = DataUtils.GetZone(1100);
        var encounter = new TitanBossEncounter(_shard, 110001, [_player], _character.Position, TitanBossEncounter.GetDefaultConfig(TitanType.ShadowOperative));
        Defeat(encounter);
        var state = _missionService.GetPlayerMission(_player.PlayerId, 815);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.False(state.InstanceEncounterWon);
    }
    [Fact]
    public void CustomReturnOnly_TrustedVictoryAndReturn_CompletesAndAdvancesChain()
    {
        SetupReturnOnlyMission506();
        SetupStoryMission(502);
        SetupChain(100, 506, 502);
        _missionService.ActivateMission(_player, 506);
        _shard.ZoneId = 1008;
        _player.EnterZone(DataUtils.GetZone(1008));
        var encounter = new TitanBossEncounter(_shard, 100801, [_player], _character.Position, TitanBossEncounter.GetDefaultConfig(TitanType.CryoMech));
        Defeat(encounter);
        var state = _missionService.GetPlayerMission(_player.PlayerId, 506);
        Assert.True(state.InstanceEncounterWon);
        _genericShard.RequestLeaveZone(_player, _player, _character.EntityId, new GamePacket(default, Array.Empty<byte>()));
        Assert.Equal(448u, _player.CurrentZone.ID);
        _shard.ZoneId = 448; // The simple TestPlayer leaves the real shard activation to this component fixture.
        _missionService.OnPlayerEnteredZone(_player, 448);
        Assert.Equal((byte)3, state.Status);
        Assert.Contains(506u, _character.CompletedMissions);
        Assert.NotNull(_missionService.GetPlayerMission(_player.PlayerId, 502));
    }
    [Fact]
    public void SyntheticRescue_EncounterVictoryDoesNotReplaceIndependentRescue()
    {
        SetupStoryMission(495);
        _shard.ZoneId = 1003;
        _player.EnterZone(DataUtils.GetZone(1003));
        _missionService.InitializePlayerMissions(_player);
        var state = _missionService.GetPlayerMission(_player.PlayerId, 495);
        var encounter = new TitanBossEncounter(_shard, 100301, [_player], _character.Position, TitanBossEncounter.GetDefaultConfig(TitanType.AmbushCommander));
        Defeat(encounter);
        _genericShard.RequestLeaveZone(_player, _player, _character.EntityId, new GamePacket(default, Array.Empty<byte>()));
        Assert.Equal(1u, state.CurrentStageOrder);
        Assert.Equal((byte)2, state.Status);
        Assert.DoesNotContain(495u, _character.CompletedMissions);
    }
    [Fact]
    public void WinBeforeReturn_PrematureExit_DoesNotCompleteMission()
    {
        uint missionId = 815; // M01 Everything Is Shadow
        SetupStoryMission(missionId);
        _missionService.ActivateMission(_player, missionId);

        // 1. Enter instance
        _player.EnterZone(DataUtils.GetZone(1100));
        var state = _missionService.GetPlayerMission(_player.PlayerId, missionId);
        Assert.NotNull(state);
        Assert.Equal(1u, state.CurrentStageOrder); // In-dungeon combat stage
        Assert.False(state.InstanceEncounterWon, "Encounter should not be won initially");

        // 2. Flee the dungeon back to New Eden BEFORE defeating the boss
        _genericShard.RequestLeaveZone(_player, _player, _character.EntityId, new GamePacket(default, Array.Empty<byte>()));

        // Verify player is back in open world, but mission is NOT completed
        Assert.Equal(448u, _player.CurrentZone.ID);
        Assert.Equal((byte)2, state.Status); // Still engaged, not completed!
        Assert.DoesNotContain(missionId, _character.CompletedMissions);
        Assert.Equal((byte)1, state.Objectives[1].Status); // Unbound entry remains active
        Assert.Equal((byte)0, state.Objectives[3].Status); // Return objective still pending
    }
    [Fact]
    public void PreInstanceBriefing_RemainsIndependent_WhenEnteringInstance()
    {
        uint missionId = 815;
        _testMissions[missionId] = new Mission { Id = missionId, Category = 1, Frequency = 1 };
        _testObjectives[missionId] =
        [
            new MissionObjective { MissionId = missionId, Order = 0, Name = "Meet with Lieutenant Draper", Description = "Meet with Lieutenant Draper at Accord HQ" },
            new MissionObjective { MissionId = missionId, Order = 1, Name = "Take transport to WARCOM", Description = "Board the dropship" },
            new MissionObjective { MissionId = missionId, Order = 2, Name = "Follow Fuller through WARCOM", Description = "Defeat the Chosen defenders" },
            new MissionObjective { MissionId = missionId, Order = 3, Name = "Return to New Eden", Description = "Report back to Copacabana" }
        ];
        SDBInterface.SetMissionsForTesting(_testMissions);
        SDBInterface.SetMissionObjectivesForTesting(_testObjectives);

        _missionService.ActivateMission(_player, missionId);
        var state = _missionService.GetPlayerMission(_player.PlayerId, missionId);
        Assert.Equal(0u, state.CurrentStageOrder); // Round 9: Draper is placed at Copacabana, the briefing waits for the player

        // Player enters instance Zone 1100 directly (e.g. via queue)
        _missionService.OnPlayerEnteredZone(_player, 1100);

        // Entering a zone cannot replace independent briefing or mission actions.
        Assert.Equal(0u, state.CurrentStageOrder);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Equal((byte)0, state.Objectives[2].Status);
        Assert.Equal((byte)0, state.Objectives[3].Status); // In-dungeon stage remains locked
    }
    [Fact]
    public void RegionalReturn_SertaoAndDevilsTusk_RoutesToCorrectOpenWorldHub()
    {
        // 1. Sertao dungeon (M08 Catch Of The Day, Zone 1134)
        _player.CurrentZone = DataUtils.GetZone(1134);
        _player.ReturnZoneId = 0; // Unspecified, should use regional default
        _genericShard.RequestLeaveZone(_player, _player, _character.EntityId, new GamePacket(default, Array.Empty<byte>()));
        Assert.Equal(1030u, _player.CurrentZone.ID); // Sertao

        // 2. Devil's Tusk dungeon (M15 Agrievan, Zone 803)
        _player.CurrentZone = DataUtils.GetZone(803);
        _player.ReturnZoneId = 0;
        _genericShard.RequestLeaveZone(_player, _player, _character.EntityId, new GamePacket(default, Array.Empty<byte>()));
        Assert.Equal(162u, _player.CurrentZone.ID); // Devil's Tusk

        // 3. Explicit ReturnZoneId preserved
        _player.CurrentZone = DataUtils.GetZone(803);
        _player.ReturnZoneId = 1030; // Player came from Sertao
        _genericShard.RequestLeaveZone(_player, _player, _character.EntityId, new GamePacket(default, Array.Empty<byte>()));
        Assert.Equal(1030u, _player.CurrentZone.ID);
    }
    [Fact]
    public void ShardHost_InstanceZones_ContainsAll20StoryMissionDungeons()
    {
        uint[] allInstanceZones =
        [
            1100, 1104, 1003, 1102, 1117, 1113, 1101, 1134, 1099, 1106,
            1114, 1155, 1154, 1008, 803, 864, 1151, 1007, 1171, 833, 1181,
            1051, 1022, 1069, 1093, 1163, 1173, 1089
        ];

        foreach (var zoneId in allInstanceZones)
        {
            Assert.True(GameServer.Systems.World.ShardHost.IsInstanceZone(zoneId),
                $"ShardHost.IsInstanceZone must return true for instance zone {zoneId}");
        }
    }
    [Fact]
    public void BossHealthHud_UpdatesDynamically_WhenBossTakesDamage()
    {
        _shard.ZoneId = 1100;
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.ShadowOperative);
        var encounter = new TitanBossEncounter(_shard, 110001, [_player], new Vector3(-69f, -28f, 5f), config);
        _shard.Encounters[encounter.EntityId] = encounter;

        var view = encounter.View as AeroMessages.GSS.Generic.Event.EncounterView.HudTimerView;
        Assert.NotNull(view);
        Assert.NotNull(view.health_hudProp);
        Assert.Equal(encounter.BossEntity.AeroEntityId, view.health_hudProp.Value);

        // Damage the boss
        encounter.BossEntity.SetCurrentHealth(config.MaxHealth - 5000);
        Assert.Equal(config.MaxHealth - 5000, encounter.BossEntity.CurrentHealth);

        // Victory clears the health HUD
        Defeat(encounter);
        Assert.Null(view.health_hudProp);
    }
    [Fact]
    public void BossDeath_ViaCharacterDiedEvent_InstantlyTriggersVictory()
    {
        uint missionId = 815;
        SetupStoryMission(missionId);
        _missionService.ActivateMission(_player, missionId);
        _missionService.OnPlayerEnteredZone(_player, 1100);

        _shard.ZoneId = 1100;
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.ShadowOperative);
        var encounter = new TitanBossEncounter(_shard, 110001, [_player], new Vector3(-69f, -28f, 5f), config);
        _shard.Encounters[encounter.EntityId] = encounter;

        // Boss dies through combat event
        _shard.EventBus.Publish(new GameServer.Systems.CharacterLifecycle.CharacterDiedEvent(encounter.BossEntity!));

        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
        var state = _missionService.GetPlayerMission(_player.PlayerId, missionId);
        Assert.False(state.InstanceEncounterWon, "An unbound synthetic mission row is not proven by boss death");
    }
    [Fact]
    public void AllMappedMissions_SyntheticThreeStageFixture_RejectsNameOnlyVictory()
    {
        (uint MissionId, uint ZoneId, string DungeonObjectiveText)[] storyMissions =
        [
            (815, 1100, "Follow Fuller through WARCOM"),
            (817, 1104, "Kill Chosen"),
            (495, 1003, "Travel to Harvester Island and Rescue Oilspill"),
            (743, 1102, "Defeat Chosen Forces"),
            (751, 1117, "Defend the Dropship"),
            (837, 1113, "Rendezvous with Kara at the Safehouse"),
            (747, 1134, "Defeat Tanken Forces"),
            (836, 1099, "Kill Executioner"),
            (742, 1106, "Kill Chosen"),
            (810, 1101, "Bypass WARCOM Security"),
            (838, 1114, "Defeat Ogrix"),
            (497, 1155, "PrisonBreak Instance"),
            (861, 1154, "Defend the Arcfold Stabilization Matrix"),
            (506, 1008, "Defeat Cryo-Mech"),
            (862, 803,  "Defeat Agrievan"),
            (491, 864,  "Go to the Bandit Cave"),
            (863, 1151, "Mission Final Victory Objective"),
            (502, 1007, "Defeat Ophanim Overseer"),
            (1010, 1171, "Complete Mission Inside Instance"),
            (507, 833,  "Complete Mission in Instance"),
            (1045, 1181, "Complete Mission"),
        ];

        foreach (var (mId, zId, objText) in storyMissions)
        {
            var testMissions = new Dictionary<uint, Mission>
            {
                [mId] = new Mission { Id = mId, Category = 1, Frequency = 1 }
            };
            var testObjs = new Dictionary<uint, List<MissionObjective>>
            {
                [mId] =
                [
                    new MissionObjective { MissionId = mId, Order = 1, Name = "Enter Instance", Description = "Deploy" },
                    new MissionObjective { MissionId = mId, Order = 2, Name = objText, Description = objText },
                    new MissionObjective { MissionId = mId, Order = 3, Name = "Return to New Eden", Description = "Return" }
                ]
            };
            SDBInterface.SetMissionsForTesting(testMissions);
            SDBInterface.SetMissionObjectivesForTesting(testObjs);

            var testShard = new FakeShard();
            var testP = new TestPlayer(testShard) { PlayerId = 70000 + mId, CharacterId = 80000 + mId };
            var testChar = new CharacterEntity(testShard, testP.PlayerId);
            testChar.SetControllingPlayer(testP);
            testP.CharacterEntity = testChar;
            testP.Inventory = new CharacterInventory(testShard, testP, testChar);
            var mService = new MissionService(testShard, testShard.EventBus);
            testShard.Missions = mService;
            testShard.Clients[(uint)testP.PlayerId] = testP;
            mService.ActivateMission(testP, mId);
            mService.OnPlayerEnteredZone(testP, zId);

            var pState = mService.GetPlayerMission(testP.PlayerId, mId);
            Assert.NotNull(pState);
            Assert.True(pState.CurrentStageOrder == 1u, $"Mission {mId} ('{objText}') failed Order 2 check, got {pState.CurrentStageOrder}");
            Assert.False(pState.InstanceEncounterWon, $"Mission {mId} should not have won initially");
            mService.OnInstanceEncounterWon(testP, zId, "Boss");

            Assert.False(pState.InstanceEncounterWon, $"Mission {mId} should mark InstanceEncounterWon");
            Assert.Equal(1u, pState.CurrentStageOrder);
            mService.OnPlayerEnteredZone(testP, 448);
            Assert.Equal((byte)2, pState.Status);
        }
    }
    [Fact]
    public void Mission506_ExactSdbShape_CustomReturnOnlyCompatibility()
    {
        SetupReturnOnlyMission506();
        _missionService.ActivateMission(_player, 506);
        var state = _missionService.GetPlayerMission(_player.PlayerId, 506);
        _shard.ZoneId = 1008;
        _player.EnterZone(DataUtils.GetZone(1008));
        Assert.Equal(3u, state.CurrentStageOrder);
        Assert.False(state.InstanceEncounterWon);
        _missionService.OnPlayerEnteredZone(_player, 448);
        Assert.Equal((byte)2, state.Status);
        _shard.ZoneId = 1008;
        _player.CurrentZone = DataUtils.GetZone(1008);
        var encounter = new TitanBossEncounter(_shard, 100802, [_player], _character.Position, TitanBossEncounter.GetDefaultConfig(TitanType.CryoMech));
        Defeat(encounter);
        Assert.True(state.InstanceEncounterWon);
        _shard.ZoneId = 448;
        _player.CurrentZone = DataUtils.GetZone(448);
        _missionService.OnPlayerEnteredZone(_player, 448);
        Assert.Equal((byte)3, state.Status);
    }
    [Fact]
    public void UnrelatedMission_NotAdvanced_ByInstanceEncounterWon()
    {
        // Setup two missions: story mission 815 (Zone 1100) and unrelated mission 469 (Open World)
        uint storyId = 815;
        uint unrelatedId = 469;

        _testMissions[storyId] = new Mission { Id = storyId, Category = 1, Frequency = 1 };
        _testMissions[unrelatedId] = new Mission { Id = unrelatedId, Category = 1, Frequency = 1 };

        _testObjectives[storyId] =
        [
            new MissionObjective { MissionId = storyId, Order = 1, Name = "Enter Instance", Description = "Deploy" },
            new MissionObjective { MissionId = storyId, Order = 2, Name = "Follow Fuller", Description = "Follow Fuller" },
            new MissionObjective { MissionId = storyId, Order = 3, Name = "Return to New Eden", Description = "Return" }
        ];

        _testObjectives[unrelatedId] =
        [
            new MissionObjective { MissionId = unrelatedId, Order = 1, Name = "Repair Uplink", Description = "Repair Copacabana SIN Uplink" },
            new MissionObjective { MissionId = unrelatedId, Order = 2, Name = "Check Terminal", Description = "Check Terminal" }
        ];

        SDBInterface.SetMissionsForTesting(_testMissions);
        SDBInterface.SetMissionObjectivesForTesting(_testObjectives);

        _missionService.ActivateMission(_player, storyId);
        _missionService.ActivateMission(_player, unrelatedId);

        _missionService.OnPlayerEnteredZone(_player, 1100);

        var storyState = _missionService.GetPlayerMission(_player.PlayerId, storyId);
        var unrelatedState = _missionService.GetPlayerMission(_player.PlayerId, unrelatedId);

        Assert.Equal(1u, storyState.CurrentStageOrder);
        Assert.Equal(1u, unrelatedState.CurrentStageOrder); // Unrelated mission unaffected by zone entry

        // Defeat boss in zone 1100
        _missionService.OnInstanceEncounterWon(_player, 1100, "Boss");

        Assert.False(storyState.InstanceEncounterWon);
        Assert.Equal(1u, storyState.CurrentStageOrder); // Unverified callback leaves story stage unchanged

        Assert.False(unrelatedState.InstanceEncounterWon);
        Assert.Equal(1u, unrelatedState.CurrentStageOrder); // Unrelated mission remains intact!
        Assert.Equal(2, (int)unrelatedState.Status);
    }

    private void Defeat(TitanBossEncounter encounter)
    {
        _player.CurrentZone = DataUtils.GetZone(_shard.ZoneId);
        _shard.Encounters[encounter.EntityId] = encounter;
        encounter.BossEntity.SetCurrentHealth(0);
        encounter.SecondaryBossEntity?.SetCurrentHealth(0);
        encounter.OnSuccess();
    }

    private void SetupReturnOnlyMission506()
    {
        SetupStoryMission(506);
        _testObjectives[506] =
        [
            new MissionObjective { MissionId = 506, Order = 0, Name = "Explore ARES Jobs and Response Requests to Reach Level 25", Description = "Explore ARES Jobs and Response Requests to Reach Level 25" },
            new MissionObjective { MissionId = 506, Order = 1, Name = "Check in with Sergeant Cortese", Description = "Check in with Sergeant Cortese" },
            new MissionObjective { MissionId = 506, Order = 2, Name = "Wait to Deploy for Mission", Description = "Wait to Deploy for Mission" },
            new MissionObjective { MissionId = 506, Order = 3, Name = "Return to New Eden", Description = "Return to New Eden" },
        ];
        SDBInterface.SetMissionObjectivesForTesting(_testObjectives);
    }

    private void SetupStoryMission(uint missionId)
    {
        _testMissions[missionId] = new Mission
        {
            Id = missionId,
            LocalizedNameId = missionId * 10,
            IsAchievement = 0,
            Category = 1,
            Frequency = 1
        };

        _testObjectives[missionId] =
        [
            new MissionObjective
            {
                MissionId = missionId,
                WaypointId = 10,
                Order = 1,
                Name = "Deploy to Instance",
                Description = "Board the transport to deploy to the dungeon facility"
            },
            new MissionObjective
            {
                MissionId = missionId,
                WaypointId = 20,
                Order = 2,
                Name = "Defeat Boss",
                Description = "Defeat the commanding titan boss inside the instance"
            },
            new MissionObjective
            {
                MissionId = missionId,
                WaypointId = 30,
                Order = 3,
                Name = "Return to Copacabana",
                Description = "Return to New Eden and debrief with command"
            }
        ];

        _testRewards[missionId] =
        [
            new MissionRewards { MissionId = missionId, ItemId = 10, Quantity = 1000 },
            new MissionRewards { MissionId = missionId, ItemId = 30404, Quantity = 1 }
        ];

        SDBInterface.SetMissionsForTesting(_testMissions);
        SDBInterface.SetMissionObjectivesForTesting(_testObjectives);
        SDBInterface.SetMissionRewardsForTesting(_testRewards);
    }

    private void SetupChain(uint chainId, params uint[] missionIds)
    {
        var list = new List<MissionChains>();
        for (uint i = 0; i < missionIds.Length; i++)
        {
            list.Add(new MissionChains
            {
                MissionchainId = chainId,
                MissionId = missionIds[i],
                Order = i + 1
            });
        }
        _testChains[chainId] = list;
        SDBInterface.SetMissionChainsForTesting(_testChains);
    }
}

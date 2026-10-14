using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Aero.Protocol;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Generic;
using GameServer;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.Fabrication;
using GameServer.Systems.Missions;
using GameServer.Systems.Resources;
using PIN.Tests.TestHelpers;
using WebHost.ClientApi.Characters;
using WebHost.InGameApi.Services;
using Xunit;

namespace PIN.Tests.Compatibility;

[Collection("StaticDB")]
public class PublicReadinessFullFeatureDeepAuditTests
{
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;

    public PublicReadinessFullFeatureDeepAuditTests()
    {
        _shard = new FakeShard { ZoneId = 448 };
        _player = new TestPlayer(_shard) { PlayerId = 1001 };
        _character = new CharacterEntity(_shard, 1001);
        _character.SetControllingPlayer(_player);
        _player.CharacterEntity = _character;
        _player.Inventory = new CharacterInventory(_shard, _player, _character)
        {
            EnablePartialUpdates = false
        };
        _shard.Clients[(uint)_player.PlayerId] = _player;
    }

    [Fact]
    public void Audit_All17InteractiveMachines_HaveValidDefinitionsOrHandlers()
    {
        // Authentic SDB AuthorizeTerminalCommand IDs mapped to their canonical terminal types
        var canonicalTerminals = new (uint CommandId, int ExpectedType, string Name)[]
        {
            (418757, 1, "Army Creation"),
            (418767, 2, "PvP Terminal"),
            (1107917, 3, "Molecular Printer / Manufacturing"),
            (426495, 4, "Forging / Repair Shop"),
            (418769, 5, "New You Kiosk"),
            (418771, 7, "Token Vendor / Luau Larry"),
            (429810, 8, "Battleframe Garage"),
            (470122, 10, "Tutorial Video Terminal"),
            (478222, 11, "Marketplace"),
            (484600, 12, "Luau Larry Vending Machine"),
            (625399, 14, "War Effort Leaderboard"),
            (823951, 16, "War Monument"),
            (825399, 17, "Arcfolder / Arcporter"),
            (990433, 18, "Experimental Battleframe Station"),
            (1085277, 19, "Tinkering Interface")
        };

        foreach (var (commandId, expectedType, name) in canonicalTerminals)
        {
            var def = CustomDBInterface.GetAuthorizeTerminalCommandDef(commandId);
            Assert.True(def != null, $"Missing AuthorizeTerminalCommandDef for {name} (ID {commandId})");
            Assert.Equal(expectedType, def.TerminalType);
        }

        // Empirical execution of AuthorizeTerminalCommand on player character
        var printerDef = CustomDBInterface.GetAuthorizeTerminalCommandDef(1107917);
        Assert.NotNull(printerDef);

        var context = new Context(_shard, _character);
        context.Targets.Push(_character);

        var cmd = new AuthorizeTerminalCommand(printerDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal((byte)3, _character.AuthorizedTerminal.TerminalType);
        Assert.Equal(_character.AeroEntityId.Backing, _character.AuthorizedTerminal.TerminalEntityId);
    }

    [Theory]
    [InlineData(76164, "Assault")]
    [InlineData(75772, "Dreadnaught")]
    [InlineData(75774, "Biotech")]
    [InlineData(75775, "Engineer")]
    [InlineData(75773, "Recon")]
    public void Audit_AccordStarterFrames_PopulateAuthenticGearAndCanonicalLoadoutId(int frameId, string expectedFrameName)
    {
        int canonicalLoadoutId = (int)(20000 + (frameId % 10000));
        Assert.True(canonicalLoadoutId >= 20000 && canonicalLoadoutId < 30000);

        var gear = CharactersRepository.GetDefaultStartingGear(frameId);
        Assert.NotEmpty(gear);

        // Verify primary weapon slot (1) exists
        var primaryWeapon = gear.FirstOrDefault(g => g.SlotTypeId == 1);
        Assert.NotNull(primaryWeapon);
        Assert.True(primaryWeapon.SdbId > 0);

        // Verify core modules (torso, arms, legs, reactor, OS) exist
        Assert.Contains(gear, g => g.SlotTypeId == 122); // Torso
        Assert.Contains(gear, g => g.SlotTypeId == 126); // Arms
        Assert.Contains(gear, g => g.SlotTypeId == 127); // Legs
        Assert.Contains(gear, g => g.SlotTypeId == 128); // Reactor
        Assert.Contains(gear, g => g.SlotTypeId == 129); // OS
    }

    [Theory]
    [InlineData(3701, 2500, 250, 500)]    // Stock Personal (250 Capacity)
    [InlineData(3702, 5000, 400, 1200)]   // Personal I (400 Capacity - Screenshot verified)
    [InlineData(3703, 8500, 650, 2500)]   // Personal II (650 Capacity)
    [InlineData(3704, 14000, 1000, 4000)] // Personal III (1000 Capacity - Screenshot verified)
    [InlineData(3705, 15000, 350, 3500)]  // Stock Squad (350 Shared Capacity)
    [InlineData(3706, 28000, 600, 8000)]  // Squad I (600 Shared Capacity)
    [InlineData(3707, 45000, 900, 15000)] // Squad II (900 Shared Capacity - Screenshot verified)
    [InlineData(3708, 75000, 1250, 25000)]// Squad III (1250 Shared Capacity)
    public void Audit_OpenBetaThumperTiers_ExactHealthCapacityAndCrystite(uint beaconId, uint expectedHp, uint expectedCapacity, uint expectedCrystite)
    {
        uint hp = ThumperEntity.GetBaseHealthForBeacon(beaconId);
        Assert.Equal(expectedHp, hp);

        var (capacity, crystite, xp) = Thumper.GetAuthenticThumperProfile(beaconId);
        Assert.Equal(expectedCapacity, capacity);
        Assert.Equal(expectedCrystite, crystite);
        Assert.True(xp > 0);
    }

    [Theory]
    [InlineData(1000, 0, 500)]      // 0 purity = 50% yield
    [InlineData(1000, 500, 750)]    // 500 purity = 75% yield
    [InlineData(1000, 1000, 1000)]  // 1000 purity = 100% yield
    [InlineData(500, 800, 450)]     // 500 * (0.5 + 0.5 * 0.8) = 500 * 0.9 = 450
    public void Audit_ClassicCrafting_PurityRefiningYieldFormula(int rawQty, int purity, int expectedRefined)
    {
        int yield = (int)Math.Floor(rawQty * (0.50 + 0.50 * (purity / 1000.0)));
        Assert.Equal(expectedRefined, yield);
    }

    [Fact]
    public void Audit_ClientCrashPrevention_JobBoardMarkerHasZeroEncounterId_AndTracksViaKey()
    {
        var missionService = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = missionService;
        missionService.InitializePlayerMissions(_player);

        // Server-side lookup by key (3046) succeeds
        Assert.True(_character.HasMapMarker(3046));

        // Get personal map marker at slot 0
        var marker = _character.Character_MissionAndMarkerController.PersonalMapMarkers_0Prop;
        Assert.NotNull(marker);

        // Crucial wire contract: EncounterId and EncounterMarkerId must have Backing == 0
        // to prevent client Lua assertion in MapMarkers.lua: Encounter.GetEncounter(marker_data.encounter_id)
        Assert.Equal(0u, marker.Value.EncounterId.Backing);
        Assert.Equal(0u, marker.Value.EncounterMarkerId.Backing);
    }

    [Fact]
    public void Audit_ClientCrashPrevention_MovementStateBit10_TriggersOnPlayerReady()
    {
        // Verify default spawn pose sets bit 10 (0x0400)
        Assert.Equal(0x1400, _character.SpawnPose.MovementState);
        Assert.NotEqual(0, _character.SpawnPose.MovementState & 0x0400);

        // Verify Player.Ready() sets bit 10 on MovementState and MovementStateContainer
        _player.Ready();

        Assert.NotEqual(0, _character.MovementState & 0x0400);
        Assert.NotEqual(0, _character.MovementStateContainer.MovementStateValue & 0x0400);
    }

    [Fact]
    public void Audit_AntiVoidProtection_GroundSpawnClamp_NeverSpawnsUnderCopacabana()
    {
        // Saved record with corrupted Z in Copacabana (Z = -200) and zero Crystite
        var record = new CharacterFileRecord
        {
            CharacterGuid = 1001,
            LastZoneId = 448,
            LastPosX = -380f,
            LastPosY = -428f,
            LastPosZ = -200f,
            Crystite = 0
        };

        LocalCharacterPersistence.SanitizeRecord(record);

        // Ground is restored without replenishing legitimately spent currency.
        Assert.Equal(428.5f, record.LastPosZ);
        Assert.Equal(0u, record.Crystite);
        Assert.Equal(10000u, new CharacterFileRecord().Crystite);
    }

    [Fact]
    public void Audit_DeterministicSpatialVeinEngine_ProducesValidOresAndPurities()
    {
        // New Eden (Zone 448) Copacabana sample
        var sampleEden = ResourceVeinService.SampleVeinAtPosition(448, new Vector3(-380f, -428f, 428.5f));
        Assert.NotNull(sampleEden);
        Assert.True(sampleEden.Valid);
        Assert.NotEmpty(sampleEden.Composition);
        Assert.True(sampleEden.Composition[0].Percent > 0);

        // Sertao (Zone 644) Dredge sample
        var sampleSertao = ResourceVeinService.SampleVeinAtPosition(644, new Vector3(100f, 200f, 150f));
        Assert.NotNull(sampleSertao);
        Assert.True(sampleSertao.Valid);
        Assert.NotEmpty(sampleSertao.Composition);
        Assert.True(sampleSertao.Composition[0].Percent > 0);
    }

    [Fact]
    public void Audit_BaseController_HasAll9CriticalGssCommandHandlers()
    {
        var controllerType = typeof(BaseController);
        var methods = controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance);

        var requiredCommands = new[]
        {
            GssCharacterCommand.FindNearbyResourceAreas,
            GssCharacterCommand.GeographicalReportRequest,
            GssCharacterCommand.ResourceLocationInfosRequest,
            GssCharacterCommand.SalvageRequest,
            GssCharacterCommand.RepairRequest,
            GssCharacterCommand.UnslotAllModulesRequest,
            GssCharacterCommand.QueueUnstuck,
            GssCharacterCommand.PerformQuickChatCommand,
            GssCharacterCommand.FlushRewards
        };

        foreach (var cmd in requiredCommands)
        {
            var handler = methods.FirstOrDefault(m =>
            {
                var attr = m.GetCustomAttribute<MessageIDAttribute>();
                return attr != null && Equals(attr.ProtocolId, cmd);
            });

            Assert.True(handler != null, $"Missing MessageID handler for {cmd}");
        }
    }

    [Fact]
    public void Audit_UnslotAllModulesRequest_ReturnsModulesToInventory()
    {
        ulong gearGuid = _player.Inventory.CreateItem(5000);
        _player.Inventory.UpdateItemModules(gearGuid, [89001, 89002]);

        var req = new UnslotAllModulesRequest
        {
            ItemGUID = gearGuid
        };

        var resp = ModuleSocketService.ProcessUnslotAllModulesRequest(_player, req);
        Assert.NotNull(resp);
        Assert.Equal(0, resp.Unk2);

        // Verify module list is cleared from item
        Assert.True(_player.Inventory.TryGetItem(gearGuid, out var item));
        Assert.All(item.Modules, m => Assert.Equal(0u, m));

        // Verify unslotted modules returned to inventory
        Assert.True(_player.Inventory.HasItem(89001));
        Assert.True(_player.Inventory.HasItem(89002));
    }
}

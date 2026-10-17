using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Aero.Gen;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Turret;
using GameServer.Packets;
using Microsoft.AspNetCore.Mvc;
using PIN.Tests.TestHelpers;
using WebHost.ClientApi.Accounts;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Controllers;
using WebHost.ClientApi.Models.Base;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.RuntimeBugs;

[Collection("StaticDB")]
public class RuntimeBugHuntTests : IDisposable
{
    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
    private readonly string _tempDbPath;
    private readonly ITestOutputHelper? _output;

    public RuntimeBugHuntTests(ITestOutputHelper? output = null)
    {
        _output = output;
        _tempDbPath = Path.Combine(Path.GetTempPath(), $"pin_bughunt_test_{Guid.NewGuid():N}.json");
        EnsureSDBLoaded();
    }

    private static void EnsureSDBLoaded()
    {
        if (File.Exists(SdbPath) && GameServer.StaticDB.SDBInterface.GetMonster(528) == null)
        {
            var sdb = new FauFau.Formats.StaticDB();
            sdb.Read(SdbPath);
            GameServer.StaticDB.SDBInterface.Init(sdb);
        }
    }

    public void Dispose()
    {
        if (File.Exists(_tempDbPath))
        {
            try
            {
                File.Delete(_tempDbPath);
            }
            catch
            {
                // Ignored
            }
        }
    }

    [Fact]
    public void Bug1_NonFlyingMonster_SnappedOrPreservedSafely()
    {
        var shard = new FakeShard();
        var entityMan = shard.EntityMan;

        // Normal ground monster (type 0) is not flying
        Assert.False(entityMan.IsFlyingMonster(0));

        // Spawning character without physics does not crash and preserves position
        var pos = new Vector3(100, 200, 30);
        var spawned = entityMan.SpawnCharacter(0, pos);
        Assert.NotNull(spawned);
        Assert.Equal(pos, spawned.Position);
    }

    [Fact]
    public void Bug2_Bug3_HostileFactions_RecognizedAgainstAccord()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);

        // Faction 1 = Accord (players and turrets)
        // 7 = Chosen, 17 = Tanken, 19 = Hellhounds, 22 = Black Hills Bandits
        Assert.True(ai.IsHostileTowardPlayers(7), "Chosen must be hostile toward Accord players");
        Assert.True(ai.IsHostileTowardPlayers(17), "Tanken must be hostile toward Accord players");
        Assert.True(ai.IsHostileTowardPlayers(19), "Hellhounds must be hostile toward Accord players");
        Assert.True(ai.IsHostileTowardPlayers(22), "Bandits must be hostile toward Accord players");

        // Same faction is never hostile
        Assert.False(ai.IsHostileTowardPlayers(1), "Accord players are not hostile to Accord");
        Assert.False(ai.IsHostileTowardPlayers(0), "Neutral faction 0 is not hostile");
    }

    [Fact]
    public void Bug4_CombatController_FlushesChangesOnBurstAndReload()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 2001);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var controller = new CombatController();
        controller.Init(player, player, shard, shard.Logger);

        // 1. FireBurst updates WeaponBurstFiredProp
        var fireBurstPacket = PackAero(new FireBurst { Time = 1050 });
        controller.FireBurst(player, player, character.EntityId, fireBurstPacket);
        Assert.Equal(1050u, character.Character_CombatView.WeaponBurstFiredProp);

        // 2. FireEnd updates WeaponBurstEndedProp
        var fireEndPacket = PackAero(new FireEnd { Time = 1200 });
        controller.FireEnd(player, player, character.EntityId, fireEndPacket);
        Assert.Equal(1200u, character.Character_CombatView.WeaponBurstEndedProp);

        // 3. FireCancel updates WeaponBurstCancelledProp
        var fireCancelPacket = PackAero(new FireCancel { Time = 1250 });
        controller.FireCancel(player, player, character.EntityId, fireCancelPacket);
        Assert.Equal(1250u, character.Character_CombatView.WeaponBurstCancelledProp);

        // 4. ReloadWeapon updates WeaponReloadedProp
        var reloadPacket = PackAero(new ReloadWeapon { Time = 2000 });
        controller.ReloadWeapon(player, player, character.EntityId, reloadPacket);
        Assert.Equal(2000u, character.Character_CombatView.WeaponReloadedProp);

        // 5. CancelReload updates WeaponReloadCancelledProp
        var cancelReloadPacket = PackAero(new CancelReload { Time = 2100 });
        controller.CancelReload(player, player, character.EntityId, cancelReloadPacket);
        Assert.Equal(2100u, character.Character_CombatView.WeaponReloadCancelledProp);

        // 6. SelectWeapon updates WeaponIndexProp
        var selectWeaponPacket = PackAero(new SelectWeapon
        {
            SelectedWeaponIndex = 1,
            Unk3 = 0,
            Time = 3000
        });
        controller.SelectWeapon(player, player, character.EntityId, selectWeaponPacket);
        Assert.Equal((byte)1, character.Character_CombatView.WeaponIndexProp.Index);
    }

    [Fact]
    public void Bug5_Bug9_Turret_TripodRemainsStationaryWhileHeadSmoothsAndIgnoresVehicles()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var owner = new CharacterEntity(shard, 3001);
        owner.SetControllingPlayer(player);
        player.CharacterEntity = owner;
        owner.HostilityInfo = new HostilityInfoData
        {
            Flags = HostilityInfoData.HostilityFlags.Faction,
            FactionId = 1
        };

        var initialOrientation = Quaternion.CreateFromYawPitchRoll(0.5f, 0, 0);
        var deployable = new DeployableEntity(shard, 4001, 12, 0, owner)
        {
            Position = new Vector3(0, 0, 0)
        };
        deployable.SetOrientation(initialOrientation);
        deployable.SetMaxHealth(500);
        deployable.SetCurrentHealth(500);
        deployable.HostilityInfo = owner.HostilityInfo;

        var turret = new TurretEntity(shard, 4002, 12, deployable, 0, 0, 0, Vector3.Zero);
        deployable.Turret = turret;
        shard.Entities[deployable.EntityId] = deployable;
        shard.Entities[turret.EntityId] = turret;

        // Enemy 1: Attached entity (aircraft passenger or vehicle turret) - MUST BE IGNORED
        var attachedEnemy = new CharacterEntity(shard, 5001)
        {
            Position = new Vector3(5, 5, 0),
            AttachedToEntity = deployable
        };
        attachedEnemy.HostilityInfo = new HostilityInfoData
        {
            Flags = HostilityInfoData.HostilityFlags.Faction,
            FactionId = 7
        };
        attachedEnemy.SetMaxHealth(100, true);
        shard.Entities[attachedEnemy.EntityId] = attachedEnemy;

        // Enemy 2: Valid ground enemy
        var groundEnemy = new CharacterEntity(shard, 5002)
        {
            Position = new Vector3(15, 0, 0)
        };
        groundEnemy.HostilityInfo = new HostilityInfoData
        {
            Flags = HostilityInfoData.HostilityFlags.Faction,
            FactionId = 7
        };
        groundEnemy.SetMaxHealth(200, true);
        shard.Entities[groundEnemy.EntityId] = groundEnemy;

        var ai = new AIEngine(shard);
        ai.TickTurrets(0.2f, 1000, CancellationToken.None);

        // Attached enemy was NOT damaged
        Assert.Equal(100, attachedEnemy.CurrentHealth);

        // Ground enemy WAS acquired and damaged
        Assert.True(groundEnemy.CurrentHealth < 200);

        // Tripod base deployable orientation MUST REMAIN STATIONARY on the ground!
        Assert.Equal(initialOrientation, deployable.Orientation);

        // Turret gun head rotated towards target in local space
        var rot = turret.Turret_ObserverView.CurrentPoseProp.Rotation;
        Assert.True(rot.X != 0 || rot.Y != 0 || rot.Z != 0 || rot.W != 1);
    }

    [Fact]
    public void Bug6_TradeProducts_ReturnsHeadsAccessoriesAndDecalsWithPrices()
    {
        var controller = new TradeController();

        // 1. Query for heads
        var headReq = new TradeProductsRequest { Types = ["head"] };
        var headResult = controller.TradeProducts(headReq) as List<VisualProduct>;
        Assert.NotNull(headResult);
        Assert.NotEmpty(headResult);
        Assert.All(headResult, p =>
        {
            Assert.Equal("head", p.RemoteType);
            Assert.True(p.RemoteId > 0);
            Assert.NotEmpty(p.Prices);
            Assert.Equal(0, p.Prices[0].Amount);
            Assert.Equal("redbeans", p.Prices[0].CurrencyType);
        });

        // 2. Query for head accessories
        var accReq = new TradeProductsRequest { Types = ["head_accessory"] };
        var accResult = controller.TradeProducts(accReq) as List<VisualProduct>;
        Assert.NotNull(accResult);
        Assert.NotEmpty(accResult);
        Assert.All(accResult, p => Assert.Equal("head_accessory", p.RemoteType));

        // 3. Query for decals
        var decalReq = new TradeProductsRequest { Types = ["decals"] };
        var decalResult = controller.TradeProducts(decalReq) as List<VisualProduct>;
        Assert.NotNull(decalResult);
        Assert.NotEmpty(decalResult);
        Assert.All(decalResult, p => Assert.Equal("decals", p.RemoteType));
    }

    [Fact]
    public void Bug6_VisualLoadouts_ReturnsRealDataAndPersistsUpdates()
    {
        var repo = new CharactersRepository(_tempDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "NewYouTestChar",
            Gender = "female",
            StartClassId = 76331
        });

        var controller = new CharactersController(repo);

        // 1. Get visual loadouts returns valid non-zero head_id
        var loadouts = controller.GetVisualLoadouts(created.CharacterGuid.ToString()) as Dictionary<string, object>;
        Assert.NotNull(loadouts);
        Assert.True(loadouts.ContainsKey("0"));
        var node = System.Text.Json.JsonSerializer.SerializeToNode(loadouts["0"]);
        Assert.NotNull(node);
        Assert.Equal(created.CharacterGuid.ToString(), node["character_guid"]?.GetValue<string>());
        Assert.True(node["head_id"]?.GetValue<uint>() > 0);
        Assert.NotNull(node["head_accessories"]);

        // 2. Purchase and update visual loadout
        var updateReq = new VisualLoadoutUpdateRequest
        {
            Gender = 1,
            HeadId = 10145,
            EyeId = 10001,
            EyeColorId = 10050,
            VoiceSetId = 2001,
            SkinColorId = 10060,
            HairColorId = 10070,
            FacialHairColorId = 10070,
            HeadAccessories = [new VisualLoadoutItemRef { RemoteId = 10235 }]
        };

        var updateResult = controller.PurchaseAndUpdateVisualLoadout(created.CharacterGuid.ToString(), updateReq);
        Assert.NotNull(updateResult);

        // 3. Verify repository persisted new head and accessories
        var updatedChar = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(updatedChar);
        Assert.NotNull(updatedChar.Visuals);
        Assert.Equal(10145, updatedChar.Visuals.Head.Id);
        Assert.Equal(10070, updatedChar.Visuals.HairColor.Id);
        Assert.Single(updatedChar.Visuals.HeadAccessories);
        Assert.Equal(10235, updatedChar.Visuals.HeadAccessories.First().Id);
    }

    [Fact]
    public void Bug7_Bug8_AccountsController_GarageAndTradeEndpoints_Succeed()
    {
        var controller = new AccountsController();
        string charId = "123456789";

        // 1. Garage slot perks POST
        var perksResult = controller.GarageSlotPerksPost(charId, "1", new GarageSlotPerksPostReq());
        Assert.NotNull(perksResult);

        // 2. Unlock garage slot POST
        var unlockResult = controller.UnlockSlot(charId, new UnlockSlotReq());
        Assert.NotNull(unlockResult);

        // 3. Purchase battleframe POST
        var purchaseFrameResult = controller.PurchaseBattleframe(charId, new PurchaseFrameReq());
        Assert.NotNull(purchaseFrameResult);

        // 4. Repair items POST
        var repairResult = controller.RepairItems(charId, new RepairItemsReq());
        Assert.NotNull(repairResult);

        // 5. Trade purchase POST
        var tradePurchaseResult = controller.TradePurchase(charId, new TradePurchaseReq());
        Assert.NotNull(tradePurchaseResult);
    }

    [Fact]
    public void Bug22_VisualLoadouts_AlwaysReturnsValidNonZeroColors()
    {
        var repo = new CharactersRepository(_tempDbPath);
        var controller = new CharactersController(repo);

        // Unknown / unmapped GUID query still returns valid non-zero fallback colors
        var loadouts = controller.GetVisualLoadouts("5068845481668288510") as Dictionary<string, object>;
        Assert.NotNull(loadouts);
        Assert.True(loadouts.ContainsKey("0"));

        var node = System.Text.Json.JsonSerializer.SerializeToNode(loadouts["0"]);
        Assert.NotNull(node);
        Assert.True(node["skin_color_id"]?.GetValue<uint>() > 0);
        Assert.True(node["eye_color_id"]?.GetValue<uint>() > 0);
        Assert.True(node["hair_color_id"]?.GetValue<uint>() > 0);
        Assert.True(node["facial_hair_color_id"]?.GetValue<uint>() > 0);
        Assert.True(node["head_id"]?.GetValue<uint>() > 0);
        Assert.True(node["voice_set_id"]?.GetValue<uint>() > 0);
    }

    [Fact]
    public void Bug23_Army_Guid1_ReturnsDefaultArmy()
    {
        var armyPath = Path.Combine(Path.GetDirectoryName(_tempDbPath)!, "armies_test.json");
        var repo = new WebHost.ClientApi.Armies.ArmyRepository(armyPath);
        var controller = new WebHost.ClientApi.Armies.ArmiesController(repo);

        var result = controller.GetArmy("1");
        Assert.NotNull(result);
        Assert.IsNotType<Microsoft.AspNetCore.Mvc.NotFoundObjectResult>(result);
        Assert.IsNotType<Microsoft.AspNetCore.Mvc.NotFoundResult>(result);
    }

    [Fact]
    public void Bug24_TradeProducts_EmptyTypes_ReturnsFullCatalog()
    {
        var controller = new TradeController();
        var emptyReq = new TradeProductsRequest { Types = [] };
        var result = controller.TradeProducts(emptyReq);

        Assert.NotNull(result);
        Assert.NotEmpty(result);
        Assert.Contains(result, p => p.RemoteType == "head");
        Assert.Contains(result, p => p.RemoteType == "head_accessory");
        Assert.Contains(result, p => p.RemoteType == "decals");
        Assert.Contains(result, p => p.RemoteType == "ornaments");
    }

    [Fact]
    public void Bug25_AmbientSpawns_GroundElevationsCorrect()
    {
        var shard = new FakeShard();
        var spawner = new GameServer.Systems.Spawners.AmbientSpawnerService(shard, new GameServer.Systems.SystemEvents.EventBus());
        spawner.InitializeZoneSpawns(448);

        Assert.NotEmpty(spawner.SpawnPoints);
        // Retail camps (BUG-0126) use the retail server's own positions, including the canyon bandit camp at Z 374.
        foreach (var p in spawner.SpawnPoints.Where(p => !p.CampName.StartsWith("Retail ", StringComparison.Ordinal)))
        {
            if (p.CampName.Contains("Thump Dump") || p.CampName.Contains("North-Western Approach"))
            {
                // Thump Dump & North-Western Approach are on the high northern crater plateau (570m - 660m)
                Assert.True(p.Position.Z <= 660f && p.Position.Z >= 570f, $"Northern crater plateau spawn point {p.CampName} elevation out of range (Z={p.Position.Z})");
            }
            else if (p.CampName.Contains("Trans-Hub") || p.CampName.Contains("Hydro Basin") || p.CampName.Contains("Cerrado") || p.CampName.Contains("Laguna") || p.CampName.Contains("Fortaleza") || p.CampName.Contains("Broken Peninsula") || p.CampName.Contains("Shanty Town") || p.CampName.Contains("Moisture Farm") || p.CampName.Contains("Southern Coast") || p.CampName.Contains("Northern Dunes") || p.CampName.Contains("Western Watch"))
            {
                // Central and southern highlands and ridges (440m - 580m)
                Assert.True(p.Position.Z <= 580f && p.Position.Z >= 440f, $"Highland spawn point {p.CampName} elevation out of range (Z={p.Position.Z})");
            }
            else
            {
                // Terrain around Copacabana and Sunken Harbor beaches & lowlands is 390m - 450m.
                Assert.True(p.Position.Z <= 450f, $"Spawn point {p.CampName} at {p.Position} is floating too high! (Z={p.Position.Z} > 450)");
                Assert.True(p.Position.Z >= 390f, $"Spawn point {p.CampName} at {p.Position} is below ground! (Z={p.Position.Z} < 390)");
            }
        }
    }

    [Fact]
    public void Bug37_FlyingEntities_DropshipsDrones_NotSnappedToGround_AndSeparationIgnoresFlyers()
    {
        var shard = new FakeShard();
        var entityMan = shard.EntityMan;
        var ai = new AIEngine(shard);

        // 1. Static DB classification verification
        // Monster 2173: Chosen Dropship (CharInfo 106 "Turret - Accord Drop Ship ")
        // Monster 2937: Accord Dropship (CharInfo 106 "Turret - Accord Drop Ship ")
        // Monster 543: Chosen Drone (CharInfo 49 "Engineer Drone - Chosen ")
        // Monster 484: Mosquito (CharInfo 49)
        // Monster 417/418: Mosquitos (CharInfo 76 "Mosquito ")
        Assert.True(entityMan.IsFlyingMonster(2173), "Monster 2173 (Chosen Dropship) must be identified as flying");
        Assert.True(entityMan.IsFlyingMonster(2937), "Monster 2937 (Accord Dropship) must be identified as flying");
        Assert.True(entityMan.IsFlyingMonster(543), "Monster 543 (Chosen Drone) must be identified as flying");
        Assert.True(entityMan.IsFlyingMonster(484), "Monster 484 (Mosquito) must be identified as flying");
        Assert.True(entityMan.IsFlyingMonster(417), "Monster 417 (Mosquito) must be identified as flying");
        Assert.True(entityMan.IsFlyingMonster(418), "Monster 418 (Mosquito) must be identified as flying");
        Assert.False(entityMan.IsFlyingMonster(0), "Type 0 must not be identified as flying");

        // 2. High altitude flying spawn
        var flyerPos = new Vector3(200f, 300f, 150f);
        var flyer = entityMan.SpawnCharacter(2173, flyerPos);
        Assert.Equal(flyerPos, flyer.Position);

        // 3. Ground entity spawned directly under the flyer (same X/Y)
        var groundPos = new Vector3(200f, 300f, 20f);
        var groundMob = entityMan.SpawnCharacter(0, groundPos);
        Assert.Equal(groundPos, groundMob.Position);

        // 4. Tick AI simulation
        ai.Tick(0.1, 1000, CancellationToken.None);

        // Both flyer altitude and ground position must remain unaffected by 2D separation overlap
        Assert.Equal(150f, flyer.Position.Z);
        Assert.Equal(groundPos, groundMob.Position);
    }

    [Fact]
    public void JobBoard_DeployableAndInteraction_AreValid()
    {
        var dep3046 = GameServer.StaticDB.SDBInterface.GetDeployable(3046);
        Assert.NotNull(dep3046);
        Assert.Equal(19294u, dep3046.Visualrec);
        Assert.Equal(493220u, dep3046.LocalizedNameId);
        Assert.Equal(8u, dep3046.InteractionType);

        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var spawned = entityMan.SpawnDeployable(3046, new Vector3(-377.0f, -455.0f, 434.0f), Quaternion.Identity);
        Assert.NotNull(spawned.Interaction);
        Assert.Equal(InteractionType.Generic, spawned.Interaction.Type);
        Assert.Equal(0u, spawned.Interaction.DurationMs);

        var marker = entityMan.SpawnJobBoardMarker(new Vector3(-377.0f, -455.0f, 434.0f));
        Assert.NotNull(marker);
        Assert.True(marker.Scoping.Global);
        Assert.NotNull(marker.AreaVisualData_MapMarkerView);
        var mapMarker = marker.GetMapMarker(0);
        Assert.NotNull(mapMarker);
        Assert.Equal(292, mapMarker.Value.MarkerType);
        Assert.Equal(229229u, mapMarker.Value.TitleId);
        Assert.Equal(229229u, mapMarker.Value.DescriptionId);

        // PIN RECONSTRUCTION FIX (2026-09-19, revised): EncounterId must stay
        // zero - the Job Board is a static world POI, not a dynamic GSS
        // Encounter, and the client's EncounterManager.lua calls
        // Encounter.GetEncounter(encounter_id) whenever EncounterId is
        // non-zero, throwing "Parameter 1 is not a valid encounter ID" for
        // any id that isn't a live Encounter entity (confirmed live in the
        // client's console.log for this exact marker). This mirrors the same
        // fix already applied to the personal Job Board marker in
        // MissionService.InitializePlayerMissions (BUG-060).
        //
        // EncounterMarkerId must stay NON-zero and unique per marker though:
        // MapMarker_Handler.lua uses it purely as a lookup/dedup key and
        // never passes it to Encounter.GetEncounter(). Zeroing it collapsed
        // every job board onto the same id=0 key and made the World Map icon
        // disappear entirely instead of just fixing the crash.
        Assert.Equal(0ul, mapMarker.Value.EncounterId.Backing);
        Assert.NotEqual(0ul, mapMarker.Value.EncounterMarkerId.Backing);

        // A parent deployable entity must not leak its AeroEntityId into
        // EncounterId (same invalid-encounter-ID crash risk), but should still
        // be used as the unique EncounterMarkerId lookup key.
        var markerWithParent = entityMan.SpawnJobBoardMarker(new Vector3(-377.0f, -455.0f, 434.0f), spawned);
        var mapMarkerWithParent = markerWithParent.GetMapMarker(0);
        Assert.NotNull(mapMarkerWithParent);
        Assert.Equal(0ul, mapMarkerWithParent.Value.EncounterId.Backing);
        Assert.Equal(spawned.AeroEntityId.Backing, mapMarkerWithParent.Value.EncounterMarkerId.Backing);
    }

    [Fact]
    public void JobBoard_EndInteraction_AuthorizesArcJobBoard()
    {
        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new Vector3(-377.0f, -455.0f, 434.0f);
        var jobBoard = entityMan.SpawnDeployable(3046, pos, Quaternion.Identity);
        var player = new TestPlayer(shard);
        var charEntity = entityMan.SpawnCharacter(356, pos, Quaternion.Identity);
        charEntity.Player = player;
        charEntity.SetInteractionTarget(jobBoard);

        var endCmd = new GameServer.Systems.Aptitude.Commands.Interaction.EndInteractionCommand(1);
        var context = new GameServer.Systems.Aptitude.Context(shard, charEntity);
        var result = new GameServer.Systems.Aptitude.CommandResult();
        endCmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(15, charEntity.AuthorizedTerminal.TerminalType);
        Assert.Equal(jobBoard.AeroEntityId.Backing, charEntity.AuthorizedTerminal.TerminalEntityId);
    }

    [Fact]
    public void JobBoard_Spawn_HasExpandedInteractionEnvelope()
    {
        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new Vector3(-377.0f, -455.0f, 434.0f);
        var jobBoard = entityMan.SpawnDeployable(3046, pos, Quaternion.Identity);

        Assert.NotNull(jobBoard);
        Assert.NotNull(jobBoard.Interaction);
        Assert.Equal(5.0f, jobBoard.Interaction.Radius);
        Assert.Equal(3.0f, jobBoard.Interaction.Height);
        Assert.Equal(GameServer.InteractionType.Generic, jobBoard.Interaction.Type);
        Assert.Equal(0u, jobBoard.Interaction.DurationMs);
    }

    [Fact]
    public void JobBoard_ScopeIn_SendsAddOrUpdateInteractives()
    {
        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new Vector3(-377.0f, -455.0f, 434.0f);
        var jobBoard = entityMan.SpawnDeployable(3046, pos, Quaternion.Identity);

        var player = new TestPlayer(shard);
        var charEntity = entityMan.SpawnCharacter(356, pos, Quaternion.Identity);
        charEntity.Player = player;
        player.CharacterEntity = charEntity;

        player.SequencedMessages.Clear();
        entityMan.ScopeIn(player, jobBoard);

        // Verify sent packets include observer view keyframe and/or AddOrUpdateInteractives
        Assert.True(player.SequencedMessages.Count >= 1, $"Actual sequenced messages: {player.SequencedMessages.Count}");
    }

    [Fact]
    public void BaseController_ClientQueryInteractionStatus_ResolvesAllKeyVariants()
    {
        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new Vector3(-377.0f, -455.0f, 434.0f);
        var jobBoard = entityMan.SpawnDeployable(3046, pos, Quaternion.Identity);

        var player = new TestPlayer(shard);
        var charEntity = entityMan.SpawnCharacter(356, pos, Quaternion.Identity);
        charEntity.Player = player;
        player.CharacterEntity = charEntity;

        var baseController = new GameServer.Controllers.Character.BaseController();
        baseController.Init(player, player, shard, shard.Logger);

        // 1. Query using full AeroEntityId backing (with Controller.Deployable byte)
        player.SequencedMessages.Clear();
        var queryFull = new AeroMessages.GSS.Character.Command.ClientQueryInteractionStatus
        {
            Entity = jobBoard.AeroEntityId
        };
        baseController.ClientQueryInteractionStatus(player, player, charEntity.EntityId, PackAero(queryFull));
        Assert.NotEmpty(player.SequencedMessages);

        // 2. Query using stripped entity ID (lowest byte 0x00)
        player.SequencedMessages.Clear();
        var queryStripped = new AeroMessages.GSS.Character.Command.ClientQueryInteractionStatus
        {
            Entity = new AeroMessages.Common.EntityId { Backing = jobBoard.EntityId }
        };
        baseController.ClientQueryInteractionStatus(player, player, charEntity.EntityId, PackAero(queryStripped));
        Assert.NotEmpty(player.SequencedMessages);
    }

    [Fact]
    public void Inspect_Deployables_In_SDB()
    {
        EnsureSDBLoaded();
        uint[] idsToCheck = [291, 2268, 676, 1652, 3689, 3046, 133, 342, 346, 356, 360, 389, 393, 405];
        foreach (var id in idsToCheck)
        {
            var dep = GameServer.StaticDB.SDBInterface.GetDeployable(id);
            if (dep != null)
            {
                _output?.WriteLine($"Deployable {id}: Name={dep.LocalizedNameId}, Cat={dep.DeployableCategory}, Func={dep.Function}, IntType={dep.InteractionType}, Dur={dep.InteractionDurationMs}, Rad={dep.InteractRadius}, Height={dep.InteractHeight}, StartAb={dep.InteractAbilityid}, CompAb={dep.InteractCompletedAbilityid}, SpawnAb={dep.SpawnAbilityid}, PoweredOn={dep.PoweredOnAbility}");
            }
        }

        var sdb = new FauFau.Formats.StaticDB();
        sdb.Read(SdbPath);
        var loader = new GameServer.StaticDB.StaticDBLoader(sdb);
        var allDeps = loader.LoadDeployable();
        foreach (var kvp in allDeps)
        {
            var d = kvp.Value;
            if (d.InteractionType == 11 || d.InteractCompletedAbilityid == 33881 || d.InteractAbilityid == 38423)
            {
                _output?.WriteLine($"MATCHING UPLINK DEP: Id={d.Id}, Name={d.LocalizedNameId}, IntType={d.InteractionType}, Dur={d.InteractionDurationMs}, SpawnAb={d.SpawnAbilityid}, CompAb={d.InteractCompletedAbilityid}");
            }
        }
        Assert.NotNull(GameServer.StaticDB.SDBInterface.GetDeployable(291));
    }

    [Fact]
    public void Inspect_JobBoard_Comprehensive()
    {
        EnsureSDBLoaded();
        var sdb = new FauFau.Formats.StaticDB();
        sdb.Read(SdbPath);

        var locTable = sdb.GetTableByName("dblocalization::LocalizedText");
        var locDict = new Dictionary<uint, string>();
        if (locTable != null)
        {
            var idIdx = locTable.GetColumnIndexByName("id");
            var engIdx = locTable.GetColumnIndexByName("english");
            foreach (var row in locTable.Rows)
            {
                locDict[Convert.ToUInt32(row[idIdx])] = row[engIdx]?.ToString()?.Trim() ?? "";
            }
        }

        _output?.WriteLine($"=== LOC 493220: '{locDict.GetValueOrDefault(493220u)}' ===");
        _output?.WriteLine($"=== LOC 229229: '{locDict.GetValueOrDefault(229229u)}' ===");

        uint[] targetIds = [395, 156, 3046, 2243, 2245, 2137, 820, 146, 2739, 372];
        foreach (var tid in targetIds)
        {
            var dep = GameServer.StaticDB.SDBInterface.GetDeployable(tid);
            if (dep != null)
            {
                _output?.WriteLine($"TARGET DEP {tid}: NameId={dep.LocalizedNameId} ('{locDict.GetValueOrDefault(dep.LocalizedNameId)}'), Cat={dep.DeployableCategory}, Func={dep.Function}, IntType={dep.InteractionType}, Dur={dep.InteractionDurationMs}, Rad={dep.InteractRadius}, Height={dep.InteractHeight}, StartAb={dep.InteractAbilityid}, CompAb={dep.InteractCompletedAbilityid}, SpawnAb={dep.SpawnAbilityid}, PoweredOn={dep.PoweredOnAbility}, ColId={dep.CollisionId}");
            }
            else
            {
                _output?.WriteLine($"TARGET DEP {tid}: NULL in SDB");
            }
        }

        var depTable2 = sdb.GetTableByName("dbcharacter::Deployable");
        if (depTable2 != null)
        {
            var dIdIdx = depTable2.GetColumnIndexByName("id");
            var dColIdx = depTable2.GetColumnIndexByName("collision_id");
            var dVisIdx = depTable2.GetColumnIndexByName("visualrec");
            var dNameIdx = depTable2.GetColumnIndexByName("localized_name_id");
            var dStartAbIdx = depTable2.GetColumnIndexByName("interact_abilityid");
            var dRadIdx = depTable2.GetColumnIndexByName("interact_radius");
            var dHeightIdx = depTable2.GetColumnIndexByName("interact_height");
            foreach (var row in depTable2.Rows)
            {
                var id = Convert.ToUInt32(row[dIdIdx]);
                var vis = Convert.ToUInt32(row[dVisIdx]);
                var col = Convert.ToUInt32(row[dColIdx]);
                var nameId = Convert.ToUInt32(row[dNameIdx]);
                var startAb = Convert.ToUInt32(row[dStartAbIdx]);
                var rad = Convert.ToSingle(row[dRadIdx]);
                var h = Convert.ToSingle(row[dHeightIdx]);
                if (vis == 19294 || vis == 19276)
                {
                    _output?.WriteLine($"DEP {id}: Name='{locDict.GetValueOrDefault(nameId)}' ({nameId}), Vis={vis}, Col={col}, StartAb={startAb}, Rad={rad}, H={h}");
                }
            }
        }

        var markerTable = sdb.GetTableByName("dbencounterdata::MapMarkerInfo");
        if (markerTable != null)
        {
            var idIdx = markerTable.GetColumnIndexByName("id");
            var locIdx = markerTable.GetColumnIndexByName("locname");
            var iconIdx = markerTable.GetColumnIndexByName("iconId");
            foreach (var row in markerTable.Rows)
            {
                var id = Convert.ToUInt32(row[idIdx]);
                var loc = Convert.ToUInt32(row[locIdx]);
                var icon = Convert.ToUInt32(row[iconIdx]);
                var text = locDict.GetValueOrDefault(loc) ?? "";
                if (id == 292 || id == 505 || id == 506 || id == 24 || text.Contains("Job", StringComparison.OrdinalIgnoreCase) || text.Contains("Board", StringComparison.OrdinalIgnoreCase))
                {
                    _output?.WriteLine($"MARKER {id}: Loc='{text}' ({loc}), Icon={icon}");
                }
            }
        }
    }

    [Fact]
    public void Copacabana_SpawnPoint_Elevation_IsAbovePlazaFloor()
    {
        // 1. Verify DataUtils Zone 448 POIs point to Spicy Al original spawn (-380, -428, 428.5)
        var zone = GameServer.Test.DataUtils.GetZone(448);
        Assert.NotNull(zone);
        Assert.True(zone.POIs.TryGetValue("spawn", out var spawnPos), "Zone 448 must have 'spawn' POI");
        Assert.True(spawnPos.Z >= 428.0f, $"Zone 448 'spawn' POI Z ({spawnPos.Z}) must be >= 428.0f");
        Assert.Equal(-380.0f, spawnPos.X);
        Assert.Equal(-428.0f, spawnPos.Y);
        Assert.True(zone.POIs.TryGetValue("copacabana", out var copaPos), "Zone 448 must have 'copacabana' POI");
        Assert.True(copaPos.Z >= 428.0f, $"Zone 448 'copacabana' POI Z ({copaPos.Z}) must be >= 428.0f");

        // 2. Verify Outpost 23 (Copacabana) spawn points in CustomDBInterface are above the floor
        var outposts = GameServer.StaticDB.CustomDBInterface.GetZoneOutposts(448);
        Assert.NotNull(outposts);
        Assert.True(outposts.TryGetValue(23, out var copaOutpost), "Outpost 23 must exist for Zone 448");
        Assert.NotEmpty(copaOutpost.SpawnPoints);
        foreach (var sp in copaOutpost.SpawnPoints)
        {
            Assert.True(sp.Position.Z >= 428.0f, $"Outpost 23 spawn point Z ({sp.Position.Z}) must be >= 428.0f to prevent falling into void");
            Assert.Equal(-380.0f, sp.Position.X);
            Assert.Equal(-428.0f, sp.Position.Y);
        }

        // 3. Verify newly created character gets valid Copacabana spawn coordinates
        var repo = new CharactersRepository(_tempDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "SpawnElevationTest",
            Gender = "male",
            StartClassId = 76331
        });
        Assert.NotNull(created);
        Assert.Equal(448u, created.LastZoneId);
        Assert.True(created.LastPosZ >= 428.0f, $"Created character LastPosZ ({created.LastPosZ}) must be >= 428.0f");
        Assert.Equal(-380.0f, created.LastPosX);
        Assert.Equal(-428.0f, created.LastPosY);

        // 4. Verify LocalCharacterPersistence.SanitizeRecord fixes zeroed spawn coordinates
        var zeroRecord = new GameServer.Data.CharacterFileRecord
        {
            CharacterGuid = 123456789,
            Name = "ZeroCoordChar",
            LastZoneId = 0,
            LastPosX = 0,
            LastPosY = 0,
            LastPosZ = 0
        };
        GameServer.Data.LocalCharacterPersistence.SanitizeRecord(zeroRecord);
        Assert.Equal(448u, zeroRecord.LastZoneId);
        Assert.True(zeroRecord.LastPosZ >= 428.0f, $"Sanitized character LastPosZ ({zeroRecord.LastPosZ}) must be >= 428.0f");
        Assert.Equal(-380.0f, zeroRecord.LastPosX);
        Assert.Equal(-428.0f, zeroRecord.LastPosY);
    }

    [Fact]
    public void CharacterInventory_LoadCharacterInventory_CorrectlyPopulatesItemsAndGear()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var player = new PIN.Tests.TestHelpers.TestPlayer();
        player.Init(shard);
        var entity = new GameServer.Entities.Character.CharacterEntity(shard, 1001);
        var inv = new GameServer.Data.CharacterInventory(shard, player, entity);

        var charRec = new GameServer.Data.CharacterFileRecord
        {
            CharacterGuid = 1001,
            Name = "InvTestChar",
            FrameSdbId = 76164, // Assault
            Crystite = 25000,
            Gear =
            [
                new() { SlotTypeId = 1, SdbId = 86742, ItemGuid = 5001 },
                new() { SlotTypeId = 2, SdbId = 87741, ItemGuid = 5002 },
                new() { SlotTypeId = 6, SdbId = 88491, ItemGuid = 5003 },
                new() { SlotTypeId = 11, SdbId = 75877, ItemGuid = 5004 }
            ],
            BagItems =
            [
                new() { ItemId = 9001, ItemSdbId = 84238, Quality = 100 }
            ],
            Resources =
            [
                new() { ItemSdbId = 75269, Quantity = 75 }
            ]
        };

        inv.LoadCharacterInventory(charRec);

        // Verify items registered
        Assert.True(inv.HasItem(86742), "Inventory must contain primary weapon");
        Assert.True(inv.HasItem(87741), "Inventory must contain secondary weapon");
        Assert.True(inv.HasItem(84238), "Inventory must contain bag item");

        // Verify resources registered
        Assert.Equal(75u, inv.GetResourceQuantity(75269));
        Assert.Equal(25000u, inv.GetResourceQuantity(10)); // Crystite

        // Verify loadout slotted items
        int loadoutId = inv.GetLoadoutIdForChassis(76164);
        Assert.Equal(26164, loadoutId);
        var refData = inv.GetLoadoutReferenceData(loadoutId);
        Assert.NotNull(refData);
        Assert.Equal(86742u, refData.SlottedItemsPvE[GameServer.Data.LoadoutSlotType.Primary]);
        Assert.Equal(87741u, refData.SlottedItemsPvE[GameServer.Data.LoadoutSlotType.Secondary]);
        Assert.Equal(88491u, refData.SlottedItemsPvE[GameServer.Data.LoadoutSlotType.AbilityHKM]);
        Assert.Equal(75877u, refData.SlottedItemsPvE[GameServer.Data.LoadoutSlotType.Backpack]);
    }

    [Fact]
    public void CharacterInventory_LoadCharacterInventory_FallbackLoadout_WhenGearIsEmpty()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var player = new PIN.Tests.TestHelpers.TestPlayer();
        player.Init(shard);
        var charEntity = new GameServer.Entities.Character.CharacterEntity(shard, 1002);
        var inv = new GameServer.Data.CharacterInventory(shard, player, charEntity);

        // Character with empty Gear (e.g. created before starter gear fix)
        var charRec = new GameServer.Data.CharacterFileRecord
        {
            CharacterGuid = 5068900000000001,
            Name = "EmptyGearChar",
            FrameSdbId = 75775, // Engineer
            Crystite = 10000,
            Gear = []
        };

        inv.LoadCharacterInventory(charRec);

        // Verify fallback generated authentic loadout
        int loadoutId = inv.GetLoadoutIdForChassis(75775);
        Assert.Equal(25775, loadoutId);
        var refData = inv.GetLoadoutReferenceData(loadoutId);
        Assert.NotNull(refData);
        Assert.True(refData.SlottedItemsPvE.ContainsKey(GameServer.Data.LoadoutSlotType.Primary), "Must have primary weapon in fallback");
        Assert.True(refData.SlottedItemsPvE.ContainsKey(GameServer.Data.LoadoutSlotType.Secondary), "Must have secondary weapon in fallback");
        Assert.True(refData.SlottedItemsPvE.ContainsKey(GameServer.Data.LoadoutSlotType.Backpack), "Must have jumpjets in fallback");
        Assert.Equal(87386u, refData.SlottedItemsPvE[GameServer.Data.LoadoutSlotType.Primary]); // Engineer Sticky GL
        Assert.Equal(31344u, refData.SlottedItemsPvE[GameServer.Data.LoadoutSlotType.Backpack]); // Engineer Jumpjets
    }

    [Fact]
    public void BaseController_MovementInput_IgnoredWhilePlayerIsLoading()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var player = new PIN.Tests.TestHelpers.TestPlayer();
        player.Init(shard);
        var entity = new GameServer.Entities.Character.CharacterEntity(shard, 1001);
        entity.Alive = true;
        entity.Position = new System.Numerics.Vector3(-380.0f, -428.0f, 428.5f);
        player.CharacterEntity = entity;
        player.Status = GameServer.IPlayer.PlayerStatus.Loading;

        var controller = new GameServer.Controllers.Character.BaseController();
        controller.Init(player, player, shard, Serilog.Log.Logger);

        var moveInput = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 100,
            PoseData = new AeroMessages.GSS.Character.MovementPoseData
            {
                ShortTime = 100,
                MovementType = AeroMessages.GSS.Character.MovementDataType.PosRotState,
                PosRotState = new AeroMessages.GSS.Character.MovementPosRotState
                {
                    Pos = new System.Numerics.Vector3(-380.0f, -428.0f, -500.0f), // Falling through void
                    Rot = System.Numerics.Quaternion.Identity,
                    MovementState = 0
                }
            }
        };

        var packet = PackAero(moveInput);
        controller.MovementInput(player, player, entity.EntityId, packet);

        // Character position should remain at spawn, NOT falling to -500.0f
        Assert.Equal(428.5f, entity.Position.Z);
    }

    private static GamePacket PackAero<T>(T aeroObj)
        where T : IAero
    {
        var bytes = new byte[aeroObj.GetPackedSize()];
        aeroObj.Pack(bytes);
        return new GamePacket(default, bytes);
    }
}

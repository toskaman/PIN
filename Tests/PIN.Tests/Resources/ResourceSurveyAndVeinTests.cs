using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using Aero.Protocol;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using TimedDailyRewardData = AeroMessages.GSS.Character.Controller.TimedDailyRewardData;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.Fabrication;
using GameServer.Systems.Resources;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Serilog;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.ResourceSystems;

[Collection("StaticDB")]
public class ResourceSurveyAndVeinTests : System.IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    public void Dispose() => _sdbGuard.Dispose(); // restore the real tables (pass 9)

    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;
    private readonly BaseController _controller;
    private readonly ILogger _logger;

    public ResourceSurveyAndVeinTests()
    {
        EnsureSDBLoaded();
        _logger = new LoggerConfiguration().CreateLogger();
        _shard = new FakeShard();
        _player = new TestPlayer(_shard);
        _character = new CharacterEntity(_shard, 2001)
        {
            Position = new Vector3(-250f, -500f, 410f),
            Player = _player,
            Character_BaseController = new AeroMessages.GSS.Character.Controller.BaseController()
        };
        _character.MovementStateContainer.Movestate = GameServer.Entities.Character.Movestate.Standing;
        _player.CharacterEntity = _character;
        _player.CurrentZone = DataUtils.GetZone(448);
        _player.Inventory = new CharacterInventory(_shard, _player, _character)
        {
            EnablePartialUpdates = false
        };

        _controller = new BaseController();
        _controller.Init(_player, _player, _shard, _logger);
    }

    private static void EnsureSDBLoaded()
    {
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (System.IO.File.Exists(sdbPath) && GameServer.StaticDB.SDBInterface.GetRootItem(56811) == null)
        {
            var sdb = new FauFau.Formats.StaticDB();
            sdb.Read(sdbPath);
            GameServer.StaticDB.SDBInterface.Init(sdb);
        }
    }

    private static GamePacket PackAero<T>(T aeroObj)
        where T : IAero
    {
        var bytes = new byte[aeroObj.GetPackedSize()];
        aeroObj.Pack(bytes);
        return new GamePacket(default, bytes);
    }

    [Fact]
    public void ResourceVeinService_GetNearbyResourceAreas_ReturnsExpectedAreas()
    {
        // Inside New Eden Copacabana shores
        var areas = ResourceVeinService.GetNearbyResourceAreas(448, new Vector3(-250f, -500f, 410f), 1500f);
        Assert.NotEmpty(areas);
        Assert.Contains(areas, a => a.NodeTypeId == 207 || a.NodeTypeId == 20);

        foreach (var area in areas)
        {
            Assert.True(area.Unk4 > 0, "Vein area radius must be positive");
            Assert.True(area.NodeTypeId > 0, "Vein node type must be positive");
        }

        // Location far from any vein returns ambient fallback area
        var remoteAreas = ResourceVeinService.GetNearbyResourceAreas(448, new Vector3(99999f, 99999f, 0f), 500f);
        Assert.Single(remoteAreas);
        Assert.Equal(20u, remoteAreas[0].NodeTypeId);
    }

    [Fact]
    public void ResourceVeinService_SampleVeinAtPosition_InsideVein_ReturnsHighPurityOre()
    {
        // Center of Copacabana Iron Ore vein
        var sample = ResourceVeinService.SampleVeinAtPosition(448, new Vector3(-250f, -500f, 410f));

        Assert.True(sample.Valid);
        Assert.True(sample.ScanId > 0);
        Assert.Equal(207u, sample.NodeTypeId);
        Assert.NotEmpty(sample.Composition);

        // First composition entry should be Iron Ore (86668) or primary mineral
        var primary = sample.Composition[0];
        Assert.Equal(86668u, primary.ItemTypeId);
        Assert.True(primary.ResourceQuality >= 1 && primary.ResourceQuality <= 1000);
        Assert.True(primary.Percent > 0.0f && primary.Percent <= 1.0f);
    }

    [Fact]
    public void ResourceVeinService_SampleVeinAtPosition_OutsideVein_ReturnsSiftedEarth()
    {
        // Far outside any known vein in zone 448
        var sample = ResourceVeinService.SampleVeinAtPosition(448, new Vector3(88888f, 88888f, 0f));

        Assert.True(sample.Valid);
        Assert.True(sample.ScanId > 0);
        Assert.Equal(20u, sample.NodeTypeId);
        Assert.NotEmpty(sample.Composition);
        Assert.Contains(sample.Composition, c => c.ItemTypeId == 30404u); // Sifted Earth
    }

    [Fact]
    public void ResourceVeinService_ResolveNodeTypeAtPosition_ResolvesAppropriateNodeType()
    {
        // Near Copacabana
        uint nodeNearCopa = ResourceVeinService.ResolveNodeTypeAtPosition(448, new Vector3(-250f, -500f, 410f));
        Assert.Equal(207u, nodeNearCopa);

        // Sertao Titanium Vein (Zone 644)
        uint nodeSertao = ResourceVeinService.ResolveNodeTypeAtPosition(644, new Vector3(200f, 500f, 150f));
        Assert.Equal(213u, nodeSertao);

        // Devil's Fang Uranium Vein (Zone 832)
        uint nodeWarfront = ResourceVeinService.ResolveNodeTypeAtPosition(832, new Vector3(100f, -200f, 250f));
        Assert.Equal(222u, nodeWarfront);

        // Remote barren ground
        uint nodeBarren = ResourceVeinService.ResolveNodeTypeAtPosition(448, new Vector3(99999f, 99999f, 0f));
        Assert.Equal(20u, nodeBarren);
    }

    [Fact]
    public void BaseController_GeographicalReportRequest_SendsGeographicalReportResponse()
    {
        var request = new GeographicalReportRequest
        {
            Feedback = GeographicalReportRequest.ClientGeographicalReportRequestFeedback.OK
        };

        _controller.GeographicalReportRequest(_player, _player, _character.EntityId, PackAero(request));

        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Fact]
    public void BaseController_FindNearbyResourceAreas_SendsFoundResourceAreas()
    {
        var request = new FindNearbyResourceAreas();

        _controller.FindNearbyResourceAreas(_player, _player, _character.EntityId, PackAero(request));

        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Fact]
    public void BaseController_ResourceLocationInfosRequest_SendsResourceLocationInfosResponse()
    {
        var request = new ResourceLocationInfosRequest();

        _controller.ResourceLocationInfosRequest(_player, _player, _character.EntityId, PackAero(request));

        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(50u)]
    public void BaseController_SalvageRequest_DismantlesItemAndAwardsCrystiteAndScrap(uint quantity)
    {
        // Create an item in player's inventory
        ulong itemGuid = _player.Inventory.CreateItem(5000);
        Assert.True(_player.Inventory.TryGetItem(itemGuid, out _));

        uint initialCrystite = _player.Inventory.GetResourceQuantity(10);
        uint initialMetal = _player.Inventory.GetResourceQuantity(75101);

        var request = new SalvageRequest
        {
            SalvageRequests =
            [
                new ItemSalvageRequest
                {
                    GUID = itemGuid,
                    SdbId = 5000,
                    Quantity = quantity
                }
            ]
        };

        _controller.SalvageRequest(_player, _player, _character.EntityId, PackAero(request));

        // Item should be consumed
        Assert.False(_player.Inventory.TryGetItem(itemGuid, out _));

        // Crystite and Salvaged Metal should be awarded
        Assert.Equal(initialCrystite + 10u, _player.Inventory.GetResourceQuantity(10));
        Assert.Equal(initialMetal + 1u, _player.Inventory.GetResourceQuantity(75101));

        // Response packet sent
        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SalvageRejectsMissingGuidOrMismatchedItemType(bool missingGuid)
    {
        var owned = _player.Inventory.CreateItem(5000);
        var crystite = _player.Inventory.GetResourceQuantity(10);
        var metal = _player.Inventory.GetResourceQuantity(75101);
        var request = new SalvageRequest
        {
            SalvageRequests = [new ItemSalvageRequest
            {
                GUID = missingGuid ? ulong.MaxValue : owned,
                SdbId = missingGuid ? 5000u : 5001u,
                Quantity = 1
            }]
        };

        _controller.SalvageRequest(_player, _player, _character.EntityId, PackAero(request));

        Assert.True(_player.Inventory.TryGetItem(owned, out _));
        Assert.Equal(crystite, _player.Inventory.GetResourceQuantity(10));
        Assert.Equal(metal, _player.Inventory.GetResourceQuantity(75101));
    }

    [Fact]
    public void BaseController_RepairRequest_ReturnsSuccess()
    {
        // Full-durability owned item: nothing to repair, nothing charged, success response.
        ulong itemGuid = _player.Inventory.CreateItem(5000);

        var request = new RepairRequest
        {
            Data = [itemGuid]
        };

        _controller.RepairRequest(_player, _player, _character.EntityId, PackAero(request));

        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Fact]
    public void BaseController_UnslotAllModulesRequest_ClearsModulesAndSendsResponse()
    {
        // Setup mock modules in SDB
        var moduleTypes = new Dictionary<uint, ItemModuleType>
        {
            [10] = new ItemModuleType { Id = 10, Color = 1 },
            [20] = new ItemModuleType { Id = 20, Color = 2 }
        };
        var modules = new Dictionary<uint, ItemModule>
        {
            [101] = new ItemModule { Id = 101, ItemModuleType = 10 },
            [102] = new ItemModule { Id = 102, ItemModuleType = 20 }
        };
        var slots = new Dictionary<uint, List<ItemModuleSlots>>
        {
            [5000] =
            [
                new ItemModuleSlots { ItemId = 5000, SlotIndex = 0, SlotColor = 1 },
                new ItemModuleSlots { ItemId = 5000, SlotIndex = 1, SlotColor = 2 }
            ]
        };
        SDBInterface.SetItemModulesForTesting(slots, modules, moduleTypes);

        ulong itemGuid = _player.Inventory.CreateItem(5000);
        _player.Inventory.UpdateItemModules(itemGuid, [101, 102]);

        var request = new UnslotAllModulesRequest
        {
            ItemGUID = itemGuid
        };

        _controller.UnslotAllModulesRequest(_player, _player, _character.EntityId, PackAero(request));

        // Modules should now be cleared on the item
        Assert.True(_player.Inventory.TryGetItem(itemGuid, out var updatedItem));
        Assert.All(updatedItem.Modules, m => Assert.Equal(0u, m));

        // And unslotted modules returned to player's inventory
        Assert.True(_player.Inventory.HasItem(101));
        Assert.True(_player.Inventory.HasItem(102));

        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Fact]
    public void BaseController_QueueUnstuck_RelocatesPlayerSafelyAndSendsForcedMovement()
    {
        var startPos = new Vector3(999f, 999f, 10f);
        _character.SetPosition(startPos);

        var request = new QueueUnstuck();

        _controller.QueueUnstuck(_player, _player, _character.EntityId, PackAero(request));

        // Player position must have changed from stuck coordinate
        Assert.NotEqual(startPos, _character.Position);

        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Fact]
    public void BaseController_QuickChatAndFlushRewards_ExecuteWithoutError()
    {
        var quickChat = new PerformQuickChatCommand
        {
            Unk1 = 1
        };
        _controller.PerformQuickChatCommand(_player, _player, _character.EntityId, PackAero(quickChat));

        var flushRewards = new FlushRewards();
        _controller.FlushRewards(_player, _player, _character.EntityId, PackAero(flushRewards));

        Assert.True(true, "QuickChat and FlushRewards executed cleanly without exception");
    }

    [Fact]
    public void Thumper_DynamicMineralExtraction_Node207_AwardsIronOreAndDispatchesResourceNodeCompleted()
    {
        var commandDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = 1,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 5000,
            Health = 2000,
        };

        // Node type 207 = Iron Ore (Item 86668)
        var thumperEntity = new ThumperEntity(_shard, 5010, 207, new Vector3(-250f, -500f, 410f), _character, commandDef);
        thumperEntity.SetProgress(1.0f);

        var participants = new HashSet<INetworkPlayer> { _player };
        var thumper = new Thumper(_shard, 6010, participants, thumperEntity);

        uint startingIron = _player.Inventory.GetResourceQuantity(86668);

        thumper.OnSuccess();

        uint endingIron = _player.Inventory.GetResourceQuantity(86668);
        Assert.True(endingIron > startingIron, "Player should receive extracted Iron Ore for node type 207");

        // Verify ReliableGss receives ResourceNodeCompletedEvent
        Assert.NotEmpty(_player.SequencedMessages);
    }

    [Fact]
    public void BaseController_Handles_DuelRequest_Dispatches_DuelNotification()
    {
        _player.SequencedMessages.Clear();

        var duelReq = new DuelRequest
        {
            Unk1 = new DuelData
            {
                Unk1 = 0,
                Unk2 = string.Empty,
                RequestingEntity = new EntityId { Backing = _character.EntityId },
                Unk3 = string.Empty,
                Unk4 = new EntityId { Backing = _character.EntityId },
                TargetName = "TargetPilot",
                Unk5 = Array.Empty<ulong>(),
                Unk6 = Array.Empty<ulong>(),
                TargetEntity = _character.EntityId
            },
            Unk2 = 1
        };

        _controller.DuelRequest(_player, _player, _character.EntityId, PackAero(duelReq));

        Assert.NotEmpty(_player.SequencedMessages);
        var sentPacket = _player.SequencedMessages.First();
        Assert.True(sentPacket.Length > 0);
    }

    [Fact]
    public void BaseController_Handles_TimedDailyRewardRequest_RollAndCommit()
    {
        _player.SequencedMessages.Clear();

        var rollReq = new TimedDailyRewardRequest
        {
            Request = TimedDailyRewardRequest.RequestType.ROLL
        };

        var baseController = _character.Character_BaseController;
        // BUG-0154: a roll needs a started, due timer (what a fresh spawn sends)
        baseController.TimedDailyRewardProp = GameServer.Systems.Economy.PlaytimeReward.OnSpawn(default, 0);
        _controller.TimedDailyRewardRequest(_player, _player, _character.EntityId, PackAero(rollReq));

        Assert.Equal(TimedDailyRewardData.TimedDailyRewardState.ROLLED, baseController.TimedDailyRewardProp.State);
        Assert.NotNull(baseController.TimedDailyRewardResultProp);

        // AUDIT pass 7 (BUG-0098): retail stage 0 rolls item 124612 "+10% CY for the next 15 minutes" (2016 capture,
        // forums "first playtime reward"); COMMIT runs its ability, which grants the crystite zone statusfx 6917
        Assert.Equal(124612u, baseController.TimedDailyRewardResultProp?.Unk1?.FirstOrDefault());

        var commitReq = new TimedDailyRewardRequest
        {
            Request = TimedDailyRewardRequest.RequestType.COMMIT
        };

        _controller.TimedDailyRewardRequest(_player, _player, _character.EntityId, PackAero(commitReq));

        Assert.True(_character.HasUnlock("statusfx", 6917), "Stage 0 reward must grant the +10% crystite zone boost (statusfx 6917)");
        // BUG-0154: the next stage starts its countdown; a second commit/roll before it is due is refused
        Assert.Equal(TimedDailyRewardData.TimedDailyRewardState.STARTED, baseController.TimedDailyRewardProp.State);
        Assert.Equal(1, baseController.TimedDailyRewardProp.Stage);
        _controller.TimedDailyRewardRequest(_player, _player, _character.EntityId, PackAero(rollReq));
        Assert.Equal(TimedDailyRewardData.TimedDailyRewardState.STARTED, baseController.TimedDailyRewardProp.State);
    }

    [Fact]
    public void ScanHammer_CooldownResolution_AndHUDTimerVerification()
    {
        var (localCd, globalCd) = AbilitySystem.GetAbilityCooldowns(34503);
        Assert.Equal(6500u, localCd);
        Assert.Equal(1200u, globalCd);

        var cdData = AbilitySystem.CreateAbilityCooldownsData(34503, 1000, _character);
        Assert.NotEmpty(cdData.ActiveCooldowns_Group1);
        var activeCd = cdData.ActiveCooldowns_Group1[0];
        Assert.Equal(34503u, activeCd.AbilityId);
        Assert.Equal(1000u, activeCd.Activated_Time);
        Assert.Equal(7500u, activeCd.ReadyAgain_Time);
        Assert.Equal(1000u, cdData.GlobalCooldown_Activated_Time);
        Assert.Equal(2200u, cdData.GlobalCooldown_ReadyAgain_Time);
    }

    [Fact]
    public void ScanHammer_MultipleActivations_EnforcesCooldownAndDoesNotConsumeInventory()
    {
        var combatController = new CombatController();
        combatController.Init(_player, _player, _shard, _logger);

        // Ensure player has Scan Hammer in inventory
        ulong hammerGuid = _player.Inventory.CreateItem(56811);
        Assert.True(hammerGuid > 0);
        int initialQty = _player.Inventory.GetItemCount(56811);
        Assert.True(initialQty >= 1);

        // First activation at t = 1000
        _shard.CurrentTimeLong = 1000;
        var query1 = new ActivateConsumable { ItemSdbId = 56811, Time = 1000 };
        combatController.ActivateConsumable(_player, _player, _character.EntityId, PackAero(query1));

        Assert.True(_character.AbilityCooldowns.TryGetValue(34503, out uint end1));
        Assert.Equal(7500u, end1);
        Assert.Equal(initialQty, _player.Inventory.GetItemCount(56811));

        // Re-activation at t = 3000 (before 6.5s cooldown expires) is blocked
        _shard.CurrentTimeLong = 3000;
        var query2 = new ActivateConsumable { ItemSdbId = 56811, Time = 3000 };
        combatController.ActivateConsumable(_player, _player, _character.EntityId, PackAero(query2));

        Assert.Equal(7500u, _character.AbilityCooldowns[34503]);
        Assert.Equal(initialQty, _player.Inventory.GetItemCount(56811));

        // Subsequent activation at t = 8000 (after 6.5s cooldown expires) succeeds
        _shard.CurrentTimeLong = 8000;
        var query3 = new ActivateConsumable { ItemSdbId = 56811, Time = 8000 };
        combatController.ActivateConsumable(_player, _player, _character.EntityId, PackAero(query3));

        Assert.True(_character.AbilityCooldowns.TryGetValue(34503, out uint end3));
        Assert.Equal(14500u, end3);
        Assert.Equal(initialQty, _player.Inventory.GetItemCount(56811));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Protocol;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Generic;
using GameServer;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.EntityManager;
using GameServer.Systems.Loot;
using GameServer.Systems.Vendor;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Vendors;

[Collection("StaticDB")]
public class VendorAndTokenMachineTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly TestNetworkClient _client;
    private readonly BaseController _characterController;
    private readonly GenericShard _genericController;

    public VendorAndTokenMachineTests()
    {
        _shard = new FakeShard();
        _shard.EntityMan = new EntityManager(_shard);
        _shard.Loot = new LootService(_shard);
        _shard.Vendors = new VendorService(_shard);

        _player = new TestPlayer();
        _client = new TestNetworkClient(_shard);

        _characterController = new BaseController();
        _characterController.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        _genericController = new GenericShard();
        _genericController.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        var character = new CharacterEntity(_shard, 2001, null)
        {
            Player = _player
        };
        character.SetPosition(new Vector3(50, 50, 0));
        _player.CharacterEntity = character;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _client, character)
        {
            EnablePartialUpdates = true
        };
        _shard.Entities[character.EntityId] = character;
    }

    public void Dispose()
    {
        SDBInterface.SetLootTablesForTesting(new Dictionary<uint, LootTable>());
        SDBInterface.SetVendorTokensForTesting();
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    [Fact]
    public void VendorService_BuildVendorProductsResponse_ReturnsDefaultCatalog()
    {
        var response = _shard.Vendors.BuildVendorProductsResponse(100);

        Assert.NotNull(response);
        Assert.Equal(100u, response.VendorId);
        Assert.NotNull(response.Products);
        Assert.True(response.Products.Length >= 5);

        // Verify Thumper, Glider, Medikit present
        Assert.Contains(response.Products, p => p.SdbId == 76331);
        Assert.Contains(response.Products, p => p.SdbId == 76132);
        Assert.Contains(response.Products, p => p.SdbId == 76164);
    }

    [Fact]
    public void GenericShard_VendorProductRequest_DispatchesCatalogResponse()
    {
        var req = new AeroMessages.GSS.Generic.VendorProductRequest
        {
            TerminalId = 555
        };

        var packet = CreatePacket(req);
        _genericController.VendorProductRequest(_client, _player, 0, packet);

        Assert.NotEmpty(_client.SequencedMessages);
    }

    [Fact]
    public void VendorService_ProcessPurchase_SuccessfulPurchaseDeductsCrystiteAndAddsItem()
    {
        // Give player 500 Crystite (SDB ID 10)
        _player.Inventory.AddResource(10, 500);
        Assert.Equal(500u, _player.Inventory.GetResourceQuantity(10));

        var catalog = _shard.Vendors.BuildVendorProductsResponse(1);
        var thumperProduct = catalog.Products.First(p => p.SdbId == 76331);
        var thumperPrice = thumperProduct.Prices.First();

        var req = new AeroMessages.GSS.Character.Command.VendorPurchaseRequest
        {
            Buyer = new EntityId { Backing = _player.CharacterEntity!.EntityId },
            ProductID = thumperProduct.GUID,
            PriceID = thumperPrice.GUID,
            HaveUnk2 = 1,
            ScuffedVendorID = 1
        };

        var response = _shard.Vendors.ProcessPurchase(_player, req);

        Assert.Equal((byte)1, response.Success);
        Assert.Equal("PURCHASE_SUCCESSFUL", response.Code);
        Assert.Equal(thumperProduct.GUID, response.ProductId);
        Assert.Equal(thumperPrice.GUID, response.PriceId);

        // 500 - 100 = 400 Crystite
        Assert.Equal(400u, _player.Inventory.GetResourceQuantity(10));
        Assert.True(_player.Inventory.HasItem(76331));
    }

    [Fact]
    public void VendorService_ProcessPurchase_InsufficientFunds_Fails()
    {
        // Player has only 10 Crystite, item costs 100
        _player.Inventory.AddResource(10, 10);

        var catalog = _shard.Vendors.BuildVendorProductsResponse(1);
        var thumperProduct = catalog.Products.First(p => p.SdbId == 76331);
        var thumperPrice = thumperProduct.Prices.First();

        var req = new AeroMessages.GSS.Character.Command.VendorPurchaseRequest
        {
            Buyer = new EntityId { Backing = _player.CharacterEntity!.EntityId },
            ProductID = thumperProduct.GUID,
            PriceID = thumperPrice.GUID,
            HaveUnk2 = 1,
            ScuffedVendorID = 1
        };

        var response = _shard.Vendors.ProcessPurchase(_player, req);

        Assert.Equal((byte)0, response.Success);
        Assert.Equal("ERR_INSUFFICIENT_FUNDS", response.Code);
        Assert.Equal(10u, _player.Inventory.GetResourceQuantity(10));
        Assert.False(_player.Inventory.HasItem(76331));
    }

    [Fact]
    public void BaseController_VendorPurchaseRequest_RoutesPurchaseAndSendsResponse()
    {
        _player.Inventory.AddResource(10, 1000);

        var catalog = _shard.Vendors.BuildVendorProductsResponse(1);
        var product = catalog.Products.First(p => p.SdbId == 76164); // Health pack
        var price = product.Prices.First();

        var req = new AeroMessages.GSS.Character.Command.VendorPurchaseRequest
        {
            Buyer = new EntityId { Backing = _player.CharacterEntity!.EntityId },
            ProductID = product.GUID,
            PriceID = price.GUID,
            HaveUnk2 = 1,
            ScuffedVendorID = 1
        };

        var packet = CreatePacket(req);
        _characterController.VendorPurchaseRequest(_client, _player, _player.CharacterEntity.EntityId, packet);

        Assert.NotEmpty(_client.SequencedMessages);
    }

    [Fact]
    public void VendorService_ProcessTokenMachineRoll_RollsLootTablesAndConsumesToken()
    {
        // Setup Loot Table 888 that drops item 76132 (Glider)
        var lootTables = new Dictionary<uint, LootTable>
        {
            { 888, new LootTable { Id = 888, Name = "VendingRoll" } }
        };
        var itemDists = new Dictionary<ushort, List<LootTableItemDist>>
        {
            {
                888,
                new List<LootTableItemDist>
                {
                    new() { LootTableId = 888, ItemdropId = 76132, MinQuantity = 1, MaxQuantity = 1, Probability = 10000 }
                }
            }
        };
        SDBInterface.SetLootTablesForTesting(lootTables, itemDists);

        // Setup Machine 1 with Token KeyItem 5001 mapping to LootTable 888
        var key = new KeyValuePair<uint, uint>(1, 5001);
        var tokenLoot = new Dictionary<KeyValuePair<uint, uint>, List<VendorTokenLootTables>>
        {
            {
                key,
                new List<VendorTokenLootTables>
                {
                    new() { MachineId = 1, KeyItemId = 5001, LootTableId = 888, LootTableScale = 1.0f }
                }
            }
        };
        SDBInterface.SetVendorTokensForTesting(lootTables: tokenLoot);

        // Player has 2 of the tokens
        _player.Inventory.AddResource(5001, 2);
        Assert.Equal(2u, _player.Inventory.GetResourceQuantity(5001));

        var req = new AeroMessages.GSS.Character.Command.VendorTokenMachineRequest
        {
            Unk1 = (byte)TokenMachineAction.Roll,
            Unk2 = 1,
            Unk3 = 1,
            Unk4 = 5001
        };

        var response = _shard.Vendors.ProcessTokenMachineRoll(_player, req);

        Assert.NotNull(response);
        Assert.Equal((byte)TokenMachineAction.Roll, response.Unk1);
        Assert.Equal((byte)TokenMachineState.Rolled, response.Unk5);
        Assert.NotEmpty(response.Unk6);
        Assert.Equal(76132u, response.Unk6[0].Unk1);

        // Token consumed (2 -> 1)
        Assert.Equal(1u, _player.Inventory.GetResourceQuantity(5001));

        // Item granted to inventory
        Assert.True(_player.Inventory.HasItem(76132));
    }

    [Fact]
    public void VendorService_ProcessTokenMachineRoll_AppliesLootTableScaleAndClampsSlots()
    {
        // Setup Loot Table 889 that drops 10 Crystite (10)
        var lootTables = new Dictionary<uint, LootTable>
        {
            { 889, new LootTable { Id = 889, Name = "ScaledRoll" } }
        };
        var itemDists = new Dictionary<ushort, List<LootTableItemDist>>
        {
            {
                889,
                new List<LootTableItemDist>
                {
                    new() { LootTableId = 889, ItemdropId = 10, MinQuantity = 10, MaxQuantity = 10, Probability = 10000 }
                }
            }
        };
        SDBInterface.SetLootTablesForTesting(lootTables, itemDists);

        // 5 loot table entries with scale 2.0 (scaled qty = 20)
        var key = new KeyValuePair<uint, uint>(106, 85771);
        var tokenLoot = new Dictionary<KeyValuePair<uint, uint>, List<VendorTokenLootTables>>
        {
            {
                key,
                new List<VendorTokenLootTables>
                {
                    new() { MachineId = 106, KeyItemId = 85771, LootTableId = 889, LootTableScale = 2.0f },
                    new() { MachineId = 106, KeyItemId = 85771, LootTableId = 889, LootTableScale = 2.0f },
                    new() { MachineId = 106, KeyItemId = 85771, LootTableId = 889, LootTableScale = 2.0f },
                    new() { MachineId = 106, KeyItemId = 85771, LootTableId = 889, LootTableScale = 2.0f },
                    new() { MachineId = 106, KeyItemId = 85771, LootTableId = 889, LootTableScale = 2.0f }
                }
            }
        };
        SDBInterface.SetVendorTokensForTesting(lootTables: tokenLoot);

        _player.Inventory.AddResource(85771, 1);

        var req = new AeroMessages.GSS.Character.Command.VendorTokenMachineRequest
        {
            Unk1 = (byte)TokenMachineAction.Roll,
            Unk2 = 1,
            Unk3 = 106,
            Unk4 = 85771
        };

        var response = _shard.Vendors.ProcessTokenMachineRoll(_player, req);

        Assert.NotNull(response);

        // Clamped to 4 slots max
        Assert.Equal(4, response.Unk6.Length);

        // Each entry had 10 * 2.0 = 20 quantity
        Assert.Equal(20u, response.Unk6[0].Unk2);
    }

    [Fact]
    public void VendorService_ProcessTokenMachineRoll_CommitAction_ReturnsIdle()
    {
        var req = new AeroMessages.GSS.Character.Command.VendorTokenMachineRequest
        {
            Unk1 = (byte)TokenMachineAction.Commit,
            Unk2 = 1,
            Unk3 = 1,
            Unk4 = 5001
        };

        var response = _shard.Vendors.ProcessTokenMachineRoll(_player, req);

        Assert.NotNull(response);
        Assert.Equal((byte)TokenMachineAction.Commit, response.Unk1);
        Assert.Equal((byte)TokenMachineState.Idle, response.Unk5);
        Assert.Empty(response.Unk6);
    }

    [Fact]
    public void BaseController_VendorTokenMachineRequest_DispatchesResponse()
    {
        var key = new KeyValuePair<uint, uint>(2, 6001);
        var displayItems = new Dictionary<KeyValuePair<uint, uint>, List<VendorTokenDisplayItems>>
        {
            {
                key,
                new List<VendorTokenDisplayItems>
                {
                    new() { MachineId = 2, KeyItemId = 6001, ItemId = 75772 }
                }
            }
        };
        SDBInterface.SetVendorTokensForTesting(displayItems: displayItems);

        var req = new AeroMessages.GSS.Character.Command.VendorTokenMachineRequest
        {
            Unk1 = 0,
            Unk2 = 1,
            Unk3 = 2,
            Unk4 = 6001
        };

        var packet = CreatePacket(req);
        _characterController.VendorTokenMachineRequest(_client, _player, _player.CharacterEntity!.EntityId, packet);

        Assert.NotEmpty(_client.SequencedMessages);
    }

    [Fact]
    public void BaseController_ClientUIEvent_And_DismissTutorialId_DoNotThrow()
    {
        var uiEvent = new AeroMessages.GSS.Character.Command.ClientUIEvent
        {
            Unk = "VendorOpened"
        };
        var uiPacket = CreatePacket(uiEvent);
        _characterController.ClientUIEvent(_client, _player, _player.CharacterEntity!.EntityId, uiPacket);

        var dismissTutorial = new AeroMessages.GSS.Character.Command.DismissTutorialId
        {
            Unk1 = 42
        };
        var dismissPacket = CreatePacket(dismissTutorial);
        _characterController.DismissTutorialId(_client, _player, _player.CharacterEntity.EntityId, dismissPacket);
    }

    private static GamePacket CreatePacket<T>(T message)
        where T : Aero.Gen.IAero
    {
        byte[] buffer = new byte[512];
        int size = message.Pack(buffer.AsSpan());
        return new GamePacket(default, buffer.AsMemory(0, size));
    }
}

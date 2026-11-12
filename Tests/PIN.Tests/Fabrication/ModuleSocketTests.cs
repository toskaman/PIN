using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character.Command;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Fabrication;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Fabrication;

[Collection("StaticDB")]
public class ModuleSocketTests : System.IDisposable
{
    private readonly FakeShard _shard;

    // AUDIT pass 9: the real module tables are restored after each test (they were left replaced, so later tests reading
    // real item modules, e.g. the Medical System prefixes, found none)
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    public void Dispose() => _sdbGuard.Dispose();

    public ModuleSocketTests()
    {
        _shard = new FakeShard();

        // Setup test module types (Color bitmask: 1=Red, 2=Yellow, 3=Orange, 4=Blue, 5=Purple, 6=Green, 7=White)
        var moduleTypes = new Dictionary<uint, ItemModuleType>
        {
            [10] = new ItemModuleType { Id = 10, Color = 1 }, // Red
            [20] = new ItemModuleType { Id = 20, Color = 2 }, // Yellow
            [30] = new ItemModuleType { Id = 30, Color = 3 }, // Orange (Red + Yellow)
            [40] = new ItemModuleType { Id = 40, Color = 4 }, // Blue
            [50] = new ItemModuleType { Id = 50, Color = 5 }, // Purple (Red + Blue)
            [60] = new ItemModuleType { Id = 60, Color = 6 }, // Green (Yellow + Blue)
            [70] = new ItemModuleType { Id = 70, Color = 7 }, // White / Omni
            [80] = new ItemModuleType { Id = 80, Color = 0 }  // Colorless
        };

        // Setup test modules
        var modules = new Dictionary<uint, ItemModule>
        {
            [101] = new ItemModule { Id = 101, ItemModuleType = 10 }, // Red Module
            [102] = new ItemModule { Id = 102, ItemModuleType = 20 }, // Yellow Module
            [103] = new ItemModule { Id = 103, ItemModuleType = 30 }, // Orange Module
            [104] = new ItemModule { Id = 104, ItemModuleType = 40 }, // Blue Module
            [105] = new ItemModule { Id = 105, ItemModuleType = 50 }, // Purple Module
            [106] = new ItemModule { Id = 106, ItemModuleType = 60 }, // Green Module
            [107] = new ItemModule { Id = 107, ItemModuleType = 70 }, // White Module
            [108] = new ItemModule { Id = 108, ItemModuleType = 80 }  // Colorless Module
        };

        // Setup test item slots: Item 5000 has Slot 0 = Red (1), Slot 1 = Yellow (2), Slot 2 = Blue (4)
        var slots = new Dictionary<uint, List<ItemModuleSlots>>
        {
            [5000] =
            [
                new ItemModuleSlots { ItemId = 5000, SlotIndex = 0, SlotColor = 1 },
                new ItemModuleSlots { ItemId = 5000, SlotIndex = 1, SlotColor = 2 },
                new ItemModuleSlots { ItemId = 5000, SlotIndex = 2, SlotColor = 4 }
            ],
            [5001] = [new ItemModuleSlots { ItemId = 5001, SlotIndex = 0, SlotColor = 0 }]
        };

        SDBInterface.SetItemModulesForTesting(slots, modules, moduleTypes);
    }

    private (TestPlayer Player, CharacterInventory Inventory) CreatePlayerWithInventory(ulong playerId)
    {
        var player = new TestPlayer(_shard) { PlayerId = playerId };
        var character = new CharacterEntity(_shard, playerId, null) { Player = player };
        var inventory = new CharacterInventory(_shard, player, character)
        {
            EnablePartialUpdates = false
        };
        player.CharacterEntity = character;
        player.Inventory = inventory;
        return (player, inventory);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(255)]
    public void UndefinedSlot_RejectsWithoutExpandingModulesOrConsumingInventory(byte index)
    {
        var (player, inventory) = CreatePlayerWithInventory(2100);
        var guid = inventory.CreateItem(5000);
        inventory.UpdateItemModules(guid, [101, 0, 0]);
        inventory.AddItemOrResource(102, 1);
        var response = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = index, SdbId = 102 }]
        });
        Assert.Equal(0, response.Unk2);
        Assert.Equal((byte)0, Assert.Single(response.Unk1).Unk2);
        Assert.True(inventory.TryGetItem(guid, out var item));
        Assert.Equal(new uint[] { 101, 0, 0 }, item.Modules);
        Assert.True(inventory.HasItem(102));
    }

    [Fact]
    public void NonSocketableItem_RejectsOwnedModuleWithoutMutation()
    {
        var (player, inventory) = CreatePlayerWithInventory(2101);
        var guid = inventory.CreateItem(9000);
        inventory.UpdateItemModules(guid, []);
        inventory.AddItemOrResource(101, 1);
        var response = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = 0, SdbId = 101 }]
        });
        Assert.NotEqual(1, response.Unk2);
        Assert.True(inventory.TryGetItem(guid, out var item));
        Assert.Empty(item.Modules);
        Assert.True(inventory.HasItem(101));
    }

    [Fact]
    public void OmniSlot_RejectsOwnedNonModuleAndPreservesPreviousModule()
    {
        var (player, inventory) = CreatePlayerWithInventory(2102);
        var guid = inventory.CreateItem(5001);
        inventory.UpdateItemModules(guid, [101]);
        inventory.AddItemOrResource(9000, 1);
        var response = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = 0, SdbId = 9000 }]
        });
        Assert.Equal(0, response.Unk2);
        Assert.True(inventory.TryGetItem(guid, out var item));
        Assert.Equal(new uint[] { 101 }, item.Modules);
        Assert.True(inventory.HasItem(9000));
        Assert.False(inventory.HasItem(101));
        Assert.False(ModuleSocketService.CanSocketModule(9000, 0));
    }

    [Fact]
    public void OmniSlot_AcceptsRealModuleThenUnslotsIt()
    {
        var (player, inventory) = CreatePlayerWithInventory(2103);
        var guid = inventory.CreateItem(5001);
        inventory.UpdateItemModules(guid, [0]);
        inventory.AddItemOrResource(104, 1);
        foreach (var module in new uint[] { 104, 0 })
        {
            var response = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
            {
                ItemGUID = guid,
                Modules = [new() { SlotIdx = 0, SdbId = module }]
            });
            Assert.Equal(1, response.Unk2);
            Assert.True(inventory.TryGetItem(guid, out var item));
            Assert.Equal(new uint[] { module }, item.Modules);
        }
        Assert.True(inventory.HasItem(104));
    }

    [Fact]
    public void MixedValidAndUndefinedSlots_PreservesPerEntryResponseAndOnlyAppliesValidChange()
    {
        var (player, inventory) = CreatePlayerWithInventory(2104);
        var guid = inventory.CreateItem(5000);
        inventory.UpdateItemModules(guid, [0, 0, 0]);
        inventory.AddItemOrResource(101, 1);
        inventory.AddItemOrResource(102, 1);
        var response = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = 0, SdbId = 101 }, new() { SlotIdx = 255, SdbId = 102 }]
        });
        Assert.Equal(0, response.Unk2);
        Assert.Equal(new byte[] { 1, 0 }, response.Unk1.Select(r => r.Unk2).ToArray());
        Assert.True(inventory.TryGetItem(guid, out var item));
        Assert.Equal(new uint[] { 101, 0, 0 }, item.Modules);
        Assert.False(inventory.HasItem(101));
        Assert.True(inventory.HasItem(102));
    }

    [Fact]
    public void RepeatedSlotIndex_DoesNotConsumeSecondModuleOrReplaceFirstAcceptedChange()
    {
        var (player, inventory) = CreatePlayerWithInventory(2105);
        var guid = inventory.CreateItem(5001);
        inventory.UpdateItemModules(guid, [0]);
        inventory.AddItemOrResource(101, 1);
        inventory.AddItemOrResource(104, 1);
        var response = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = 0, SdbId = 101 }, new() { SlotIdx = 0, SdbId = 104 }]
        });
        Assert.Equal(0, response.Unk2);
        Assert.Equal(new byte[] { 1, 0 }, response.Unk1.Select(r => r.Unk2).ToArray());
        Assert.True(inventory.TryGetItem(guid, out var item));
        Assert.Equal(new uint[] { 101 }, item.Modules);
        Assert.False(inventory.HasItem(101));
        Assert.True(inventory.HasItem(104));
    }

    [Fact]
    public void AcceptedReplacementChangesModuleWithoutIncreasingOccupiedSocketCount()
    {
        var (player, inventory) = CreatePlayerWithInventory(2110);
        var guid = inventory.CreateItem(5000);
        inventory.UpdateItemModules(guid, [101, 0, 0]);
        inventory.AddItemOrResource(107, 1);
        var response = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = 0, SdbId = 107 }]
        });
        Assert.Equal(1, response.Unk2);
        Assert.True(inventory.TryGetItem(guid, out var item));
        Assert.Equal(new uint[] { 107, 0, 0 }, item.Modules);
        Assert.Equal(1, item.Modules.Count(id => id != 0));
        Assert.True(inventory.HasItem(101));
        Assert.False(inventory.HasItem(107));
    }

    [Theory]
    [InlineData(true, true, 107u, true, false)]
    [InlineData(true, true, 107u, true, true)]
    [InlineData(false, true, 107u, false, false)]
    [InlineData(true, false, 107u, false, false)]
    [InlineData(true, true, 101u, false, false)]
    [InlineData(true, true, 0u, false, false)]
    [InlineData(true, true, 999999u, false, false)]
    public void WeaponUpgradeCreditRequiresChangedModuleOnEquippedPrimary(bool primary, bool active, uint module, bool credited, bool finish)
    {
        var (player, inventory) = CreatePlayerWithInventory(2120);
        var guid = inventory.CreateItem(5000);
        inventory.UpdateItemModules(guid, [101, 0, 0]);
        inventory.AddItemOrResource(107, 1);
        inventory.AddLoadout(new AeroMessages.GSS.Character.Event.Loadout
        {
            FrameLoadoutId = 1, ChassisID = 76164, LoadoutName = "test", LoadoutType = "pve",
            LoadoutConfigs = [new() { ConfigName = "pve", Visuals = [], Perks = [], Items = [new() { ItemGUID = guid, SlotIndex = (byte)(primary ? LoadoutSlotType.Primary : LoadoutSlotType.Secondary) }] }]
        });
        if (!active)
        {
            var otherGuid = inventory.CreateItem(5000);
            inventory.AddLoadout(new AeroMessages.GSS.Character.Event.Loadout
            {
                FrameLoadoutId = 2, ChassisID = 76164, LoadoutName = "active", LoadoutType = "pve",
                LoadoutConfigs = [new() { ConfigName = "pve", Visuals = [], Perks = [], Items = [new() { ItemGUID = otherGuid, SlotIndex = (byte)LoadoutSlotType.Primary }] }]
            });
        }
        player.CharacterEntity!.CurrentLoadout = new CharacterLoadout { LoadoutID = active ? 1 : 2, ChassisID = 76164 };
        _shard.Missions = new GameServer.Systems.Missions.MissionService(_shard, _shard.EventBus);
        var state = new GameServer.Systems.Missions.PlayerMissionState { MissionId = 635, Status = 2, CurrentStageOrder = 1 };
        state.Objectives[1] = new() { ObjectiveIdx = 1, Order = 1, Status = 1, Title = "Slot Weapon Upgrade", Description = "Upgrade Primary Weapon", TargetCount = 1 };
        if (!finish)
        {
            state.Objectives[2] = new() { ObjectiveIdx = 2, Order = 2, Status = 0, Title = "Return", TargetCount = 1 };
        }
        ((GameServer.Systems.Missions.MissionService)_shard.Missions).SetPlayerMissionForTesting(player.PlayerId, state);
        ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid, Modules = [new() { SlotIdx = 0, SdbId = module }]
        });
        Assert.Equal(credited ? (byte)2 : (byte)1, state.Objectives[1].Status);
        if (finish)
        {
            Assert.Equal((byte)3, state.Status);
            Assert.Contains(635u, player.CharacterEntity.CompletedMissions);
        }
    }

    [Fact]
    public void CanSocketModule_PrimaryColorValidation()
    {
        // Red slot (1)
        Assert.True(ModuleSocketService.CanSocketModule(101, 1));  // Red module in Red slot
        Assert.False(ModuleSocketService.CanSocketModule(102, 1)); // Yellow module in Red slot
        Assert.False(ModuleSocketService.CanSocketModule(104, 1)); // Blue module in Red slot

        // Yellow slot (2)
        Assert.False(ModuleSocketService.CanSocketModule(101, 2)); // Red module in Yellow slot
        Assert.True(ModuleSocketService.CanSocketModule(102, 2));  // Yellow module in Yellow slot
        Assert.False(ModuleSocketService.CanSocketModule(104, 2)); // Blue module in Yellow slot

        // Blue slot (4)
        Assert.False(ModuleSocketService.CanSocketModule(101, 4)); // Red module in Blue slot
        Assert.False(ModuleSocketService.CanSocketModule(102, 4)); // Yellow module in Blue slot
        Assert.True(ModuleSocketService.CanSocketModule(104, 4));  // Blue module in Blue slot
    }

    [Fact]
    public void CanSocketModule_HybridAndOmniColorValidation()
    {
        // Orange module (3 = 1+2) fits Red (1) and Yellow (2), but not Blue (4)
        Assert.True(ModuleSocketService.CanSocketModule(103, 1));
        Assert.True(ModuleSocketService.CanSocketModule(103, 2));
        Assert.False(ModuleSocketService.CanSocketModule(103, 4));

        // Purple module (5 = 1+4) fits Red (1) and Blue (4), but not Yellow (2)
        Assert.True(ModuleSocketService.CanSocketModule(105, 1));
        Assert.False(ModuleSocketService.CanSocketModule(105, 2));
        Assert.True(ModuleSocketService.CanSocketModule(105, 4));

        // Green module (6 = 2+4) fits Yellow (2) and Blue (4), but not Red (1)
        Assert.False(ModuleSocketService.CanSocketModule(106, 1));
        Assert.True(ModuleSocketService.CanSocketModule(106, 2));
        Assert.True(ModuleSocketService.CanSocketModule(106, 4));

        // White module (7) fits all slots
        Assert.True(ModuleSocketService.CanSocketModule(107, 1));
        Assert.True(ModuleSocketService.CanSocketModule(107, 2));
        Assert.True(ModuleSocketService.CanSocketModule(107, 4));

        // Colorless module (0) fits all slots
        Assert.True(ModuleSocketService.CanSocketModule(108, 1));
        Assert.True(ModuleSocketService.CanSocketModule(108, 2));
        Assert.True(ModuleSocketService.CanSocketModule(108, 4));

        // Empty module ID (0) always fits (unslotting)
        Assert.True(ModuleSocketService.CanSocketModule(0, 1));
        Assert.True(ModuleSocketService.CanSocketModule(0, 2));
        Assert.True(ModuleSocketService.CanSocketModule(0, 4));
    }

    [Fact]
    public void ProcessSlotModuleRequest_ValidSocketing_UpdatesModulesAndConsumesItem()
    {
        var (player, inventory) = CreatePlayerWithInventory(2001);

        // Create target gear item 5000
        ulong gearGuid = inventory.CreateItem(5000);
        inventory.UpdateItemModules(gearGuid, [0, 0, 0]);

        // Add red module 101 to player's inventory
        inventory.AddItemOrResource(101, 1);
        Assert.True(inventory.HasItem(101));

        // Request socketing red module 101 into slot 0 (Red slot)
        var req = new SlotModuleRequest
        {
            ItemGUID = gearGuid,
            Modules =
            [
                new SlotModuleRequestData { SlotIdx = 0, SdbId = 101 }
            ]
        };

        var resp = ModuleSocketService.ProcessSlotModuleRequest(player, req);

        Assert.NotNull(resp);
        Assert.Equal(1, resp.Unk2); // 1 = Success
        Assert.Equal(gearGuid, resp.ItemGUID);
        Assert.Single(resp.Unk1);
        Assert.Equal(101u, resp.Unk1[0].Unk1);
        Assert.Equal((byte)1, resp.Unk1[0].Unk2); // 1 = ok

        // Check gear has module 101 in slot 0
        Assert.True(inventory.TryGetItem(gearGuid, out var updatedItem));
        Assert.Equal(101u, updatedItem.Modules[0]);

        // Check module 101 was consumed from inventory
        Assert.False(inventory.HasItem(101));
    }

    [Fact]
    public void ProcessSlotModuleRequest_IncompatibleSlot_Rejects()
    {
        var (player, inventory) = CreatePlayerWithInventory(2002);

        // Create target gear item 5000
        ulong gearGuid = inventory.CreateItem(5000);
        inventory.UpdateItemModules(gearGuid, [0, 0, 0]);

        // Add red module 101 to player's inventory
        inventory.AddItemOrResource(101, 1);

        // Attempt to slot red module 101 into slot 1 (Yellow slot) -> Incompatible!
        var req = new SlotModuleRequest
        {
            ItemGUID = gearGuid,
            Modules =
            [
                new SlotModuleRequestData { SlotIdx = 1, SdbId = 101 }
            ]
        };

        var resp = ModuleSocketService.ProcessSlotModuleRequest(player, req);

        Assert.NotNull(resp);
        Assert.Equal(0, resp.Unk2); // 0 = Failure
        Assert.Single(resp.Unk1);
        Assert.Equal((byte)0, resp.Unk1[0].Unk2); // 0 = not ok

        // Item modules unaffected
        Assert.True(inventory.TryGetItem(gearGuid, out var item));
        Assert.Equal(0u, item.Modules[1]);

        // Module not consumed
        Assert.True(inventory.HasItem(101));
    }

    [Fact]
    public void ProcessSlotModuleRequest_Unslotting_ReturnsModuleToInventory()
    {
        var (player, inventory) = CreatePlayerWithInventory(2003);

        // Create target gear item 5000 with module 101 pre-slotted in slot 0
        ulong gearGuid = inventory.CreateItem(5000);
        inventory.UpdateItemModules(gearGuid, [101, 0, 0]);

        // Request unslotting (module = 0)
        var req = new SlotModuleRequest
        {
            ItemGUID = gearGuid,
            Modules =
            [
                new SlotModuleRequestData { SlotIdx = 0, SdbId = 0 }
            ]
        };

        var resp = ModuleSocketService.ProcessSlotModuleRequest(player, req);

        Assert.NotNull(resp);
        Assert.Equal(1, resp.Unk2); // Success

        // Slot 0 is now 0
        Assert.True(inventory.TryGetItem(gearGuid, out var item));
        Assert.Equal(0u, item.Modules[0]);

        // Previous module 101 returned to inventory
        Assert.True(inventory.HasItem(101));
    }
}

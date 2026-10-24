using System;
using System.Collections.Generic;
using System.Linq;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Enums;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Characters;

[Collection("StaticDB")]
public sealed class ChassisIdentityPersistenceTests
{
    private static readonly uint[] Frames = [75772, 76164, 75774, 75775, 75773, 76331];

    public ChassisIdentityPersistenceTests() => Assert.True(AuditSdb.Available);

    private static CharacterInventory Inventory()
    {
        _ = AuditSdb.Raw;
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { CharacterId = 0x8100, PlayerId = 0x8100 };
        var character = new CharacterEntity(shard, 0x8100) { Player = player };
        player.CharacterEntity = character;
        return player.Inventory = new CharacterInventory(shard, player, character);
    }

    private static CharacterFileRecord Record(InventorySnapshot snapshot) => new()
    {
        CharacterGuid = 0x8100,
        FrameSdbId = 76331,
        InventorySchema = 1,
        Unlocks = new() { ["battleframe"] = [76331] },
        BagItems = snapshot.BagItems,
        Resources = snapshot.Resources,
        Crystite = snapshot.Crystite,
        LoadoutGear = snapshot.LoadoutGear,
    };

    private static CharacterFileRecord Seed()
    {
        var inventory = Inventory();
        inventory.LoadHardcodedInventory();
        Assert.True(inventory.EnsureBattleframeLoadout(76331));
        inventory.SetResource(10, 4321);
        inventory.SetResource(75101, 77);
        inventory.SetResourceQuality(75101, 640);
        var record = Record(inventory.CreateSnapshot());
        for (int i = 0; i < Frames.Length; i++)
        {
            var chassis = Assert.Single(record.BagItems.Where(x => x.ItemSdbId == Frames[i]));
            chassis.ItemId = 0x2100_0000_0000_0001ul + (ulong)i;
            chassis.Durability = (uint)(701 + i);
            chassis.Modules = [123u + (uint)i, 456u];
        }
        return record;
    }

    private static string[] Descriptors(InventorySnapshot snapshot) => snapshot.BagItems
        .Select(x => $"{x.ItemId}:{x.ItemSdbId}:{x.Durability}:{string.Join(",", x.Modules ?? [])}")
        .OrderBy(x => x, StringComparer.Ordinal).ToArray();

    [Fact]
    public void SchemaSnapshot_PreservesAllSixExactChassisDescriptorsAcrossTwoReconnects()
    {
        var record = Seed();
        var expected = Descriptors(new InventorySnapshot { BagItems = record.BagItems });
        var expectedGear = record.LoadoutGear.SelectMany(x => x.Value.Select(g => $"{x.Key}:{g.ConfigIndex}:{g.SlotTypeId}:{g.ItemGuid}:{g.SdbId}:{g.Durability}:{string.Join(",", g.Modules ?? [])}")).OrderBy(x => x).ToArray();
        for (int login = 0; login < 2; login++)
        {
            var inventory = Inventory();
            inventory.LoadCharacterInventory(record);
            var snapshot = inventory.CreateSnapshot();
            Assert.Equal(expected, Descriptors(snapshot));
            Assert.Equal(expectedGear, snapshot.LoadoutGear.SelectMany(x => x.Value.Select(g => $"{x.Key}:{g.ConfigIndex}:{g.SlotTypeId}:{g.ItemGuid}:{g.SdbId}:{g.Durability}:{string.Join(",", g.Modules ?? [])}")).OrderBy(x => x).ToArray());
            Assert.Equal(4321u, snapshot.Crystite);
            Assert.Equal(77u, inventory.GetResourceQuantity(75101));
            Assert.Equal(640u, inventory.GetResourceQuality(75101));
            Assert.Equal(26331, inventory.GetLoadoutIdForChassis(76331));
            foreach (var frame in Frames) Assert.Single(inventory.Items.Values.Where(x => x.SdbId == frame));
            record = Record(snapshot);
        }
    }

    [Fact]
    public void AllocatingNewItem_DoesNotOverwriteAnExistingSavedGuidAtNextAllocatorValue()
    {
        var inventory = Inventory();
        ulong reserved = (100001ul << 8) | (byte)GuidService.AdditionalTypes.Item;
        inventory.RegisterItem(reserved, 76331, 777, [123]);
        var created = inventory.CreateItem(142183);
        Assert.NotEqual(reserved, created);
        Assert.True(inventory.TryGetItem(reserved, out var saved));
        Assert.Equal(76331u, saved.SdbId);
        Assert.Equal(777, saved.Durability);
        Assert.Equal(new uint[] { 123 }, saved.Modules);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DuplicateChassis_SelectsFirstValidDescriptorWithoutGrowth(int duplicateOrder)
    {
        var record = Seed();
        var original = record.BagItems.First(x => x.ItemSdbId == 76331);
        var duplicate = new ItemsFileRecord { ItemId = original.ItemId + 100, ItemSdbId = 76331, Durability = 5, Modules = [999] };
        if (duplicateOrder == 0) record.BagItems.Add(duplicate); else record.BagItems.Insert(0, duplicate);
        var expected = record.BagItems.First(x => x.ItemSdbId == 76331);
        var inventory = Inventory();
        inventory.LoadCharacterInventory(record);
        var chassis = Assert.Single(inventory.Items.Values.Where(x => x.SdbId == 76331));
        Assert.Equal(expected.ItemId, chassis.GUID);
        Assert.Equal(expected.Durability, (uint?)chassis.Durability);
        Assert.Equal(expected.Modules, chassis.Modules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MalformedChassisCollision_PreservesUnrelatedBagItem(bool chassisFirst)
    {
        var record = Seed();
        var chassis = record.BagItems.First(x => x.ItemSdbId == 76331);
        var legitimate = new ItemsFileRecord { ItemId = chassis.ItemId, ItemSdbId = 142183, Durability = 811, Modules = [987] };
        if (chassisFirst) record.BagItems.Add(legitimate); else record.BagItems.Insert(0, legitimate);
        var inventory = Inventory();
        inventory.LoadCharacterInventory(record);
        Assert.True(inventory.TryGetItem(legitimate.ItemId, out var saved));
        Assert.Equal(142183u, saved.SdbId);
        Assert.Equal(811, saved.Durability);
        Assert.Equal(new uint[] { 987 }, saved.Modules);
        Assert.NotEqual(legitimate.ItemId, Assert.Single(inventory.Items.Values.Where(x => x.SdbId == 76331)).GUID);
    }

    [Theory]
    [InlineData(0ul)]
    [InlineData(0x4646_0000_0000_0001ul)]
    public void MissingOrSharedChassisGuid_MigratesOnceThenRemainsStable(ulong invalidGuid)
    {
        var record = Seed();
        record.BagItems.First(x => x.ItemSdbId == 76331).ItemId = invalidGuid;
        var first = Inventory(); first.LoadCharacterInventory(record);
        var migrated = Assert.Single(first.Items.Values.Where(x => x.SdbId == 76331));
        Assert.NotEqual(0ul, migrated.GUID);
        Assert.NotEqual(0x4646ul, migrated.GUID >> 48);
        var second = Inventory(); second.LoadCharacterInventory(Record(first.CreateSnapshot()));
        Assert.Equal(migrated.GUID, Assert.Single(second.Items.Values.Where(x => x.SdbId == 76331)).GUID);
    }

    [Fact]
    public void RestoredChassis_NewRewardRemainsExactlyOnceAfterReconnect()
    {
        var first = Inventory(); first.LoadCharacterInventory(Seed());
        var reward = first.CreateItem(142183);
        var before = first.CreateSnapshot();
        var second = Inventory(); second.LoadCharacterInventory(Record(before));
        Assert.True(second.TryGetItem(reward, out var item));
        Assert.Equal(142183u, item.SdbId);
        Assert.Equal(Descriptors(before), Descriptors(second.CreateSnapshot()));
    }

    [Fact]
    public void UnsupportedBagChassis_DoesNotGrantOwnedLoadout()
    {
        var record = Seed();
        record.BagItems.Add(new ItemsFileRecord { ItemId = 0x2100_0000_0000_0100, ItemSdbId = 999999 });
        var inventory = Inventory(); inventory.LoadCharacterInventory(record);
        Assert.Equal(0, inventory.GetLoadoutIdForChassis(999999));
        Assert.Equal(Frames.OrderBy(x => x), inventory.GetLoadoutChassisIds().OrderBy(x => x));
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void LegacyDescriptors_PreserveIdentityWithoutAddingFallbackDuplicates(int schema)
    {
        var record = Seed(); record.InventorySchema = schema;
        var expected = record.BagItems.First(x => x.ItemSdbId == 76331);
        var inventory = Inventory(); inventory.LoadCharacterInventory(record);
        var actual = Assert.Single(inventory.Items.Values.Where(x => x.SdbId == 76331));
        Assert.Equal(expected.ItemId, actual.GUID);
        Assert.Equal(expected.Modules, actual.Modules);
    }

    [Fact]
    public void MissingBag_GeneratesOneChassisPerOwnedFrame()
    {
        var record = Seed(); record.BagItems = null;
        var inventory = Inventory(); inventory.LoadCharacterInventory(record);
        foreach (var frame in Frames) Assert.Single(inventory.Items.Values.Where(x => x.SdbId == frame));
    }

    [Fact]
    public void FailedRestore_ClearsTemporaryGuidReservations()
    {
        var inventory = Inventory();
        var record = Seed();
        record.Resources = [null];
        Assert.Throws<NullReferenceException>(() => inventory.LoadCharacterInventory(record));
        var field = typeof(CharacterInventory).GetField("_restoringItemGuids", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.Empty(Assert.IsType<HashSet<ulong>>(field.GetValue(inventory)));
    }

    [Theory]
    [InlineData(0ul)]
    [InlineData(1536337344062485245ul)]
    [InlineData(2256965954967900669ul)]
    [InlineData(8885818829252295677ul)]
    [InlineData(0x4646_0000_0000_0001ul)]
    public void SharedDuplicateBeforeValidChassis_PrefersGenuineDescriptor(ulong shared)
    {
        var record = Seed();
        var genuine = record.BagItems.First(x => x.ItemSdbId == 76331);
        record.BagItems.Insert(0, new ItemsFileRecord { ItemId = shared, ItemSdbId = 76331, Durability = 1 });
        var inventory = Inventory(); inventory.LoadCharacterInventory(record);
        var actual = Assert.Single(inventory.Items.Values.Where(x => x.SdbId == 76331));
        Assert.Equal(genuine.ItemId, actual.GUID);
        Assert.Equal(genuine.Durability, (uint?)actual.Durability);
        Assert.Equal(genuine.Modules, actual.Modules);
    }

    [Fact]
    public void EquippedGuidCollision_PreservesGearAndAllocatesDifferentChassis()
    {
        var record = Seed();
        var equipped = record.LoadoutGear["76164"][0];
        record.BagItems.First(x => x.ItemSdbId == 76331).ItemId = equipped.ItemGuid;
        var inventory = Inventory(); inventory.LoadCharacterInventory(record);
        Assert.True(inventory.TryGetItem(equipped.ItemGuid, out var gear));
        Assert.Equal(equipped.SdbId, gear.SdbId);
        Assert.NotEqual(equipped.ItemGuid, Assert.Single(inventory.Items.Values.Where(x => x.SdbId == 76331)).GUID);
    }

    [Fact]
    public void CrossFrameSharedGuid_MigratesBothWithoutLosingEitherChassis()
    {
        var record = Seed();
        record.BagItems.First(x => x.ItemSdbId == 76331).ItemId = record.BagItems.First(x => x.ItemSdbId == 76164).ItemId;
        var inventory = Inventory(); inventory.LoadCharacterInventory(record);
        Assert.NotEqual(Assert.Single(inventory.Items.Values.Where(x => x.SdbId == 76331)).GUID, Assert.Single(inventory.Items.Values.Where(x => x.SdbId == 76164)).GUID);
    }

    [Fact]
    public void ConfiguredUnownedBagFrame_DoesNotGrantLoadout()
    {
        var record = Seed(); record.BagItems.Add(new ItemsFileRecord { ItemId = 0x2100_0000_0000_0111, ItemSdbId = 75777 });
        var inventory = Inventory(); inventory.LoadCharacterInventory(record);
        Assert.Equal(0, inventory.GetLoadoutIdForChassis(75777));
    }

    [Fact]
    public void LegacyPlaceholderGear_DoesNotOverwriteSavedBagAtNextAllocatorValue()
    {
        var inventory = Inventory();
        inventory.LoadCharacterInventory(new CharacterFileRecord { FrameSdbId = 76164, InventorySchema = 0, Gear = [new GearFileRecord { ItemGuid = 0, SdbId = 5000, SlotTypeId = 1 }] });
        var legacyAllocated = inventory.Items.Values.Single(x => x.SdbId == 5000).GUID;
        var record = new CharacterFileRecord { FrameSdbId = 76164, InventorySchema = 0, BagItems = [new ItemsFileRecord { ItemId = legacyAllocated, ItemSdbId = 142183 }], Gear = [new GearFileRecord { ItemGuid = 0, SdbId = 5000, SlotTypeId = 1 }] };
        var restored = Inventory(); restored.LoadCharacterInventory(record);
        Assert.True(restored.TryGetItem(legacyAllocated, out var saved));
        Assert.Equal(142183u, saved.SdbId);
        Assert.Single(restored.Items.Values.Where(x => x.SdbId == 5000));
    }

}

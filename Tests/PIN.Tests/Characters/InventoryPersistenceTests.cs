using System.Collections.Generic;
using System.Linq;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.Persistence;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Characters;

/// <summary>
/// Release gate 2026-09-28: inventory changes (loot, Crystite, crafted items, equipped gear) are persisted and
/// restored exactly, without re-adding the fallback starter bag on every login.
/// </summary>
[Collection("StaticDB")]
public sealed class InventoryPersistenceTests
{
    public InventoryPersistenceTests()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
    }

    private static (TestPlayer Player, CharacterInventory Inventory) NewPlayer(ulong id = 0x5100)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { CharacterId = id, PlayerId = id, SocketId = (uint)id, Status = IPlayer.PlayerStatus.Playing };
        var character = new CharacterEntity(shard, id) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);
        return (player, player.Inventory);
    }

    private static CharacterFileRecord ToRecord(InventorySnapshot snap) => new()
    {
        CharacterGuid = 0x5100,
        FrameSdbId = 76164,
        InventorySchema = 1,
        BagItems = snap.BagItems,
        Resources = snap.Resources,
        Crystite = snap.Crystite,
        LoadoutGear = snap.LoadoutGear,
    };

    [Fact]
    public void Snapshot_RoundTripsBagResourcesCrystiteAndGear()
    {
        var (_, inv) = NewPlayer();
        inv.LoadHardcodedInventory();
        inv.SetResource(10, 4321);
        inv.SetResource(75101, 77);
        var crafted = inv.CreateItemWithDurability(5000, 640);

        var snap = inv.CreateSnapshot();
        Assert.Contains(snap.BagItems, b => b.ItemId == crafted && b.Durability == 640);
        Assert.Equal(4321u, snap.Crystite);
        Assert.Contains(snap.Resources, r => r.ItemSdbId == 75101 && r.Quantity == 77);
        Assert.DoesNotContain(snap.Resources, r => r.ItemSdbId == 10);
        Assert.True(snap.LoadoutGear.ContainsKey("76164"));

        var (_, restored) = NewPlayer();
        restored.LoadCharacterInventory(ToRecord(snap));
        var again = restored.CreateSnapshot();

        Assert.Equal(snap.BagItems.Select(b => b.ItemId).OrderBy(x => x), again.BagItems.Select(b => b.ItemId).OrderBy(x => x));
        Assert.Equal(4321u, again.Crystite);
        Assert.Equal(77u, restored.GetResourceQuantity(75101));
        Assert.True(restored.TryGetItem(crafted, out var item));
        Assert.Equal(640, item.Durability);
        Assert.Equal(
            snap.LoadoutGear["76164"].Select(g => (g.ConfigIndex, g.SlotTypeId, g.ItemGuid)).OrderBy(x => x),
            again.LoadoutGear["76164"].Select(g => (g.ConfigIndex, g.SlotTypeId, g.ItemGuid)).OrderBy(x => x));
    }

    [Fact]
    public void RepeatedLogins_DoNotDuplicateStarterItems()
    {
        var (_, first) = NewPlayer();
        first.LoadHardcodedInventory();
        var snap = first.CreateSnapshot();
        int bag = snap.BagItems.Count;
        int gear = snap.LoadoutGear.Values.Sum(g => g.Count);

        for (int login = 0; login < 3; login++)
        {
            var (_, inv) = NewPlayer();
            inv.LoadCharacterInventory(ToRecord(snap));
            snap = inv.CreateSnapshot();
        }

        Assert.Equal(bag, snap.BagItems.Count);
        Assert.Equal(gear, snap.LoadoutGear.Values.Sum(g => g.Count));
    }

    /// <summary>RELEASE_TODO "stabilité des identités": every item must keep its GUID and SDB id across repeated logins.</summary>
    [Fact]
    public void RepeatedLogins_KeepEveryItemIdentity()
    {
        var (_, first) = NewPlayer();
        first.LoadHardcodedInventory();
        first.CreateItemWithDurability(5000, 640);
        var snap = first.CreateSnapshot();
        var expected = snap.BagItems.Select(b => (b.ItemId, b.ItemSdbId)).OrderBy(x => x).ToList();
        var expectedGear = snap.LoadoutGear.SelectMany(kv => kv.Value.Select(g => (kv.Key, g.ConfigIndex, g.SlotTypeId, g.ItemGuid))).OrderBy(x => x).ToList();

        for (int login = 0; login < 3; login++)
        {
            var (_, inv) = NewPlayer();
            inv.LoadCharacterInventory(ToRecord(snap));
            snap = inv.CreateSnapshot();
            Assert.Equal(expected, snap.BagItems.Select(b => (b.ItemId, b.ItemSdbId)).OrderBy(x => x).ToList());
            Assert.Equal(expectedGear, snap.LoadoutGear.SelectMany(kv => kv.Value.Select(g => (kv.Key, g.ConfigIndex, g.SlotTypeId, g.ItemGuid))).OrderBy(x => x).ToList());
        }
    }

    /// <summary>Same identity check on the real saved characters (ServerData, read-only copy in memory).</summary>
    [Fact]
    public void RealSavedCharacters_KeepEveryItemIdentityAcrossLogins()
    {
        var dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "PIN.sln")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        var path = dir == null ? null : System.IO.Path.Combine(dir, "ServerData", "characters.json");
        if (path == null || !System.IO.File.Exists(path))
        {
            return;
        }

        var records = System.Text.Json.JsonSerializer.Deserialize<List<CharacterFileRecord>>(System.IO.File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        foreach (var record in records.Where(r => r.BagItems != null && r.BagItems.Count > 0))
        {
            var (_, inv) = NewPlayer(record.CharacterGuid);
            inv.LoadCharacterInventory(record);
            var snap = inv.CreateSnapshot();
            var expected = snap.BagItems.Select(b => (b.ItemId, b.ItemSdbId)).OrderBy(x => x).ToList();
            Assert.Equal(record.BagItems.Select(b => b.ItemId).Distinct().Count(), record.BagItems.Count);

            var (_, again) = NewPlayer(record.CharacterGuid);
            record.BagItems = snap.BagItems;
            record.LoadoutGear = snap.LoadoutGear;
            record.Resources = snap.Resources;
            // Match SaveInventory: the first persisted full snapshot completes schema-0 migration.
            record.InventorySchema = 1;
            again.LoadCharacterInventory(record);
            Assert.Equal(expected, again.CreateSnapshot().BagItems.Select(b => (b.ItemId, b.ItemSdbId)).OrderBy(x => x).ToList());
        }
    }

    [Fact]
    public void Autosave_WritesOnlyChangedPlayingCharacters()
    {
        var writes = new List<ulong>();
        var previous = InventoryAutosave.Writer;
        var previousReader = InventoryAutosave.Reader;
        InventoryAutosave.Writer = (id, _) => { writes.Add(id); return true; };
        InventoryAutosave.Reader = () => new();
        try
        {
            var (player, inv) = NewPlayer(0x5200);
            InventoryAutosave.Forget(player.CharacterId);
            inv.LoadHardcodedInventory();

            Assert.Equal(1, InventoryAutosave.SaveDirty([player], background: false));
            Assert.Equal(0, InventoryAutosave.SaveDirty([player], background: false)); // unchanged

            inv.AddResource(75101, 5);
            Assert.Equal(1, InventoryAutosave.SaveDirty([player], background: false));

            player.Status = IPlayer.PlayerStatus.Loading; // mid-login / zone change: never persist
            inv.AddResource(75101, 5);
            Assert.Equal(0, InventoryAutosave.SaveDirty([player], background: false));

            player.Status = IPlayer.PlayerStatus.Playing;
            Assert.True(InventoryAutosave.SaveNow(player));
            Assert.Equal(3, writes.Count);
        }
        finally
        {
            InventoryAutosave.Writer = previous;
            InventoryAutosave.Reader = previousReader;
        }
    }

    [Fact]
    public void Autosave_MergesWebSideGrantsInsteadOfOverwritingThem()
    {
        var (player, inv) = NewPlayer(0x5300);
        InventoryAutosave.Forget(player.CharacterId);
        inv.LoadHardcodedInventory();
        inv.SetResource(10, 1000);
        inv.SetResource(75101, 10);

        var file = new CharacterFileRecord
        {
            CharacterGuid = player.CharacterId,
            Crystite = 1000,
            Resources = [new ResourcesFileRecord { ItemSdbId = 75101, Quantity = 10 }],
            BagItems = [],
        };
        Assert.False(InventoryAutosave.MergeExternalChanges(player, file)); // baseline

        // Web host: mail claim +250 Crystite, +5 metal, one new item; market sale removes nothing here.
        file.Crystite = 1250;
        file.Resources = [new ResourcesFileRecord { ItemSdbId = 75101, Quantity = 15 }];
        file.BagItems = [new ItemsFileRecord { ItemId = 0x0ABC_DEF0_0000_01FD, ItemSdbId = 5000, Durability = 1000 }];
        Assert.True(InventoryAutosave.MergeExternalChanges(player, file));

        Assert.Equal(1250u, inv.GetResourceQuantity(10));
        Assert.Equal(15u, inv.GetResourceQuantity(75101));
        Assert.True(inv.TryGetItem(0x0ABC_DEF0_0000_01FD, out _));

        // Web host debit (market purchase -300)
        file.Crystite = 950;
        Assert.True(InventoryAutosave.MergeExternalChanges(player, file));
        Assert.Equal(950u, inv.GetResourceQuantity(10));

        // No external change: nothing applied
        Assert.False(InventoryAutosave.MergeExternalChanges(player, file));
    }
}

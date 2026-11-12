using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Characters;

/// <summary>
/// BUG-0156: Accord Merit Points (80404) are a basic item the SDB flags as a resource. Granted as item instances,
/// each point was its own inventory entry (hundreds per character, client "resource item in the items pile").
/// </summary>
[Collection("StaticDB")]
public class ResourceFlaggedItemTests
{
    private const uint AccordMeritPoints = 80404;

    [Fact]
    public void AccordMeritPoints_AreGrantedAsOneResourceStack()
    {
        Assert.True(AuditSdb.Available, "Installed prod-1962 SDB is required for this integration check.");
        _ = AuditSdb.Raw;
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10006) { Player = player };
        var inventory = new CharacterInventory(shard, player, character) { EnablePartialUpdates = false };

        Assert.True(CharacterInventory.IsResourceFlagged(AccordMeritPoints));
        inventory.AddItemOrResource(AccordMeritPoints, 25);
        inventory.AddItemOrResource(AccordMeritPoints, 5);

        Assert.Equal(30u, inventory.GetResourceQuantity(AccordMeritPoints));
        Assert.Equal(0, inventory.GetItemCount(AccordMeritPoints));
        Assert.True(inventory.ConsumeItemOrResource(AccordMeritPoints, 10));
        Assert.Equal(20u, inventory.GetResourceQuantity(AccordMeritPoints));
    }

    [Fact]
    public void WeaponsAndFlaggedConsumables_StayItems()
    {
        Assert.True(AuditSdb.Available, "Installed prod-1962 SDB is required for this integration check.");
        _ = AuditSdb.Raw;

        // 87302 is a weapon; 75117 is a consumable that carries the same SDB flag and keeps its item handling.
        Assert.False(CharacterInventory.IsResourceFlagged(87302));
        Assert.False(CharacterInventory.IsResourceFlagged(75117));
    }
}

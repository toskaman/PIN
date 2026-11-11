using System.Linq;
using AeroMessages.GSS.Character.Event;
using GameServer.Data;
using GameServer.Entities.Character;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Characters;

/// <summary>BUG-0150: an inventory over the 764-item full packet must still deliver equipped gear and chassis.</summary>
[Collection("StaticDB")]
public class FullInventoryOrderTests
{
    [Fact]
    public void EquippedGearAndChassis_ComeFirst_EvenInAHugeInventory()
    {
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10005) { Player = player };
        var inventory = new CharacterInventory(shard, player, character);

        for (int i = 0; i < 1000; i++)
        {
            inventory.RegisterItem(0, 87302);
        }

        var weapon = inventory.RegisterItem(0, 87302);
        var chassis = inventory.RegisterItem(0, 76331);
        inventory.AddLoadout(new Loadout
        {
            FrameLoadoutId = 26331,
            ChassisID = 76331,
            LoadoutConfigs =
            [
                new LoadoutConfig
                {
                    Items = [new LoadoutConfig_Item { SlotIndex = (byte)LoadoutSlotType.Primary, ItemGUID = weapon }],
                    Visuals = [],
                    Perks = []
                }
            ]
        });

        var ordered = inventory.OrderItemsForFullInventory();

        Assert.Equal(1002, ordered.Length);
        Assert.Equal(1002, ordered.Select(i => i.GUID).Distinct().Count());
        var firstTwo = ordered.Take(2).Select(i => i.GUID).ToHashSet();
        Assert.Contains(weapon, firstTwo);
        Assert.Contains(chassis, firstTwo);
        Assert.True(CharacterInventory.FullInventoryOverflowChunk < 255);
        Assert.NotEqual(0, ordered.First(i => i.GUID == weapon).DynamicFlags & (byte)GameServer.Enums.ItemDynamicFlags.IsEquipped);
        Assert.Equal(0, ordered.First(i => i.GUID != weapon && i.SdbId == 87302).DynamicFlags & (byte)GameServer.Enums.ItemDynamicFlags.IsEquipped);
    }
}

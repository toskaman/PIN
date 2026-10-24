using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Transactions;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>
/// Release gate 2026-09-28: perk lock-in, garage slot unlock and repair are validated against the prod-1962 SDB and
/// the live server inventory instead of answering success without a transaction.
/// </summary>
[Collection("StaticDB")]
public sealed class GarageTransactionTests
{
    private const uint Assault = 76164;

    public GarageTransactionTests()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
    }

    private static (TestPlayer Player, CharacterInventory Inventory, int LoadoutId) NewCharacter(uint level)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { CharacterId = 0x7777_0000_0000_0100ul, PlayerId = 0x7777_0000_0000_0100ul };
        var character = new CharacterEntity(shard, 0x7777_0000_0000_0100ul) { Player = player };
        player.CharacterEntity = character;
        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        inventory.LoadHardcodedInventory();
        character.FrameProgression.LoadFromFile(null, 0, Assault, (int)level, 0);
        character.BindFrameProgression(Assault);
        return (player, inventory, inventory.GetLoadoutIdForChassis(Assault));
    }

    [Theory]
    [InlineData(1u, 0u)]
    [InlineData(9u, 0u)]
    [InlineData(10u, 1u)]
    [InlineData(30u, 21u)] // PerkBandwidth of the level-30 character in the 2016-11-15 retail capture
    [InlineData(40u, 31u)]
    [InlineData(45u, 36u)]
    public void PerkPool_FollowsSdbPerkPointsPerLevel(uint level, uint expected)
        => Assert.Equal(expected, PerkLoadoutRules.BandwidthForLevel(level));

    [Fact]
    public void PerkCosts_ComeFromPerkPointCategory()
    {
        Assert.Equal(1u, PerkLoadoutRules.PerkCost(85810));
        Assert.Equal(3u, PerkLoadoutRules.PerkCost(85815));
        Assert.Equal(6u, PerkLoadoutRules.PerkCost(85809));
        Assert.Equal(9u, PerkLoadoutRules.PerkCost(85807));
        Assert.Null(PerkLoadoutRules.PerkCost(123));
    }

    [Fact]
    public void PerkValidation_RejectsOverBudgetDuplicateUnknownAndTooManySlots()
    {
        Assert.True(PerkLoadoutRules.Validate([85807, 85809, 85815, 85810], 30).Success); // 19/21
        Assert.Equal("ERR_PERK_POINTS", PerkLoadoutRules.Validate([85807, 85808, 85809], 30).Code); // 24/21
        Assert.Equal("ERR_PERK_DUPLICATE", PerkLoadoutRules.Validate([85810, 85810], 30).Code);
        Assert.Equal("ERR_PERK_UNKNOWN", PerkLoadoutRules.Validate([123], 30).Code);
        Assert.Equal("ERR_PERK_SLOTS", PerkLoadoutRules.Validate([85810], 9).Code); // no pool before level 10
        Assert.True(PerkLoadoutRules.Validate([], 1).Success);
    }

    [Fact]
    public void SetPerks_AppliesOnlyToOwnedLoadoutWithinThatFramesPool()
    {
        var (player, inventory, loadoutId) = NewCharacter(30);

        var ok = TransactionService.SetPerks(player, loadoutId, [85807, 85809, 85815, 85810]);
        Assert.True(ok.Success, ok.Message);
        Assert.Equal(new uint[] { 85807, 85809, 85815, 85810 }, inventory.GetLoadoutReferenceData(loadoutId) != null ? PerksOf(inventory, loadoutId) : null);

        var over = TransactionService.SetPerks(player, loadoutId, [85807, 85808, 85809]);
        Assert.False(over.Success);
        Assert.Equal(new uint[] { 85807, 85809, 85815, 85810 }, PerksOf(inventory, loadoutId)); // unchanged

        Assert.Equal("ERR_LOADOUT_NOT_OWNED", TransactionService.SetPerks(player, 999_999, [85810]).Code);
    }

    private static uint[] PerksOf(CharacterInventory inventory, int loadoutId)
    {
        var field = typeof(CharacterInventory).GetField("_loadouts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var dict = (System.Collections.IDictionary)field.GetValue(inventory)!;
        dynamic loadout = dict[loadoutId]!;
        return ((uint[])loadout.LoadoutConfigs[0].Perks).ToArray();
    }

    [Theory]
    [InlineData(7u, 2u, false)] // Ability 1 needs level 3
    [InlineData(7u, 3u, true)]
    [InlineData(6u, 9u, false)] // HKM needs level 10
    [InlineData(6u, 10u, true)]
    public void UnlockSlot_FollowsLoadoutSlotLevelRequirement(uint slotId, uint level, bool expected)
    {
        var (player, _, _) = NewCharacter(level);
        Assert.Equal(expected, TransactionService.UnlockSlot(player, Assault, slotId).Success);
    }

    [Fact]
    public void UnlockSlot_RejectsUnownedFrameAndUnknownSlot()
    {
        var (player, _, _) = NewCharacter(45);
        Assert.Equal("ERR_FRAME_NOT_OWNED", TransactionService.UnlockSlot(player, 1, 7).Code);
        Assert.Equal("ERR_SLOT_UNKNOWN", TransactionService.UnlockSlot(player, Assault, 9999).Code);
    }

    [Fact]
    public void Repair_RestoresDurabilityAndDebitsCrystiteAtomically()
    {
        var (player, inventory, _) = NewCharacter(10);
        inventory.SetResource(TransactionService.CrystiteSdbId, 500);
        var damaged = inventory.CreateItemWithDurability(5000, 600);
        var full = inventory.CreateItem(5000);

        var result = TransactionService.Repair(player, [damaged, full]);

        Assert.True(result.Success, result.Message);
        Assert.True(inventory.TryGetItem(damaged, out var item));
        Assert.Equal(RepairRules.MaxDurability, item.Durability);
        uint cost = RepairRules.Cost(5000, 600);
        Assert.InRange(cost, 1u, 500u);
        Assert.Equal(500u - cost, inventory.GetResourceQuantity(TransactionService.CrystiteSdbId));
    }

    [Fact]
    public void Repair_WithoutFundsOrForeignItem_ChangesNothing()
    {
        var (player, inventory, _) = NewCharacter(10);
        inventory.SetResource(TransactionService.CrystiteSdbId, 0);
        var damaged = inventory.CreateItemWithDurability(5000, 600);

        Assert.Equal("ERR_INSUFFICIENT_FUNDS", TransactionService.Repair(player, [damaged]).Code);
        Assert.Equal("ERR_ITEM_NOT_OWNED", TransactionService.Repair(player, [damaged, 42ul]).Code);
        Assert.True(inventory.TryGetItem(damaged, out var item));
        Assert.Equal(600, item.Durability);
        Assert.Equal(0u, inventory.GetResourceQuantity(TransactionService.CrystiteSdbId));
    }

    [Fact]
    public void Bridge_ResolvesConnectedCharacterOnly()
    {
        var (player, _, loadoutId) = NewCharacter(30);
        var missing = TransactionBridge.Handle(new TransactionBridgeRequest { RequestId = "a", Action = "perks", CharacterId = 1, LoadoutId = loadoutId, Perks = [85810] }, [player]);
        Assert.False(missing.Success);
        Assert.Equal("ERR_NOT_CONNECTED", missing.Code);

        var ok = TransactionBridge.Handle(new TransactionBridgeRequest { RequestId = "b", Action = "perks", CharacterId = player.CharacterId, LoadoutId = loadoutId, Perks = [85810] }, [player]);
        Assert.True(ok.Success, ok.Message);
        Assert.Equal("b", ok.RequestId);

        var bad = TransactionBridge.Handle(new TransactionBridgeRequest { RequestId = "c", Action = "steal", CharacterId = player.CharacterId }, [player]);
        Assert.Equal("ERR_UNKNOWN_ACTION", bad.Code);
    }
}

using System;
using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.Transactions;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Shared.Common.Economy;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>
/// Round 6 (2026-09-28): repair cost = the client's own formula; battleframe purchase, trade purchases and the
/// Crystite → Credits exchange are server-authoritative (research/testing/ROUND6_RESEARCH_20260928.md).
/// </summary>
[Collection("StaticDB")]
public sealed class StoreTransactionTests
{
    private const uint Assault = 76164;
    private const uint Firecat = 76133;
    private const uint Tigerclaw = 76132;

    public StoreTransactionTests()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
        EconomyLedger.Directory = null;
        EconomyLedger.ResetMemory();
    }

    private static (TestPlayer Player, CharacterInventory Inventory) NewCharacter(ulong id)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { CharacterId = id, PlayerId = id, SocketId = (uint)(id >> 8) };
        var character = new CharacterEntity(shard, id) { Player = player };
        player.CharacterEntity = character;
        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        inventory.LoadHardcodedInventory();
        character.FrameProgression.LoadFromFile(null, 0, Assault, 10, 0);
        character.BindFrameProgression(Assault);
        return (player, inventory);
    }

    [Fact]
    public void RepairCost_FollowsTheClientFormula()
    {
        // CU of a level-1 Common basic item is 1: (1.8 * 1 * 0.053 + 100) * damage.
        Assert.Equal(1f, RepairRules.CrystiteUnits(0, 1, 1));
        Assert.Equal(100u, RepairRules.CostFromUnits(1f, 0));
        Assert.Equal(50u, RepairRules.CostFromUnits(1f, 500));
        Assert.Equal(1u, RepairRules.CostFromUnits(1f, 999)); // at least 1
        Assert.Equal(0u, RepairRules.CostFromUnits(1f, 1000));

        // g(L): 1, then g*1.06 + 0.5 per level; Epic (10) weapon (3).
        float g = 1f;
        for (int i = 1; i < 40; i++)
        {
            g = (g * 1.06f) + 0.5f;
        }

        Assert.Equal(10f * 3f * g, RepairRules.CrystiteUnits(1, 4, 40), 3);
        Assert.InRange(RepairRules.CostFromUnits(RepairRules.CrystiteUnits(1, 4, 40), 0), 300u, 360u);
        Assert.Equal(0f, RepairRules.CrystiteUnits(1, 6, 40)); // outside the quality table
    }

    [Fact]
    public void Frame_PurchasedWithRedBeans_GrantsOwnershipOnce()
    {
        var (player, inventory) = NewCharacter(0x7771_0000_0000_0100ul);
        player.CharacterEntity!.SetRedBeans(150);

        var result = TransactionService.PurchaseFrame(player, Firecat, "redbean");

        Assert.True(result.Success, result.Message);
        Assert.Equal(50u, player.CharacterEntity.RedBeans);
        Assert.Contains(Firecat, inventory.GetLoadoutChassisIds());
        Assert.True(player.CharacterEntity.HasUnlock("battleframe", Firecat));
        Assert.Equal("ERR_FRAME_OWNED", TransactionService.PurchaseFrame(player, Firecat, "redbean").Code);
        Assert.Equal(50u, player.CharacterEntity.RedBeans);
    }

    [Fact]
    public void Frame_PurchaseWithoutFunds_OrNotForSale_ChangesNothing()
    {
        var (player, inventory) = NewCharacter(0x7772_0000_0000_0100ul);
        player.CharacterEntity!.SetRedBeans(99);

        Assert.False(TransactionService.PurchaseFrame(player, Firecat, "redbean").Success);
        Assert.Equal("ERR_INSUFFICIENT_FUNDS", TransactionService.PurchaseFrame(player, Tigerclaw, "battleframe_token").Code);
        Assert.Equal("ERR_FRAME_NOT_FOR_SALE", TransactionService.PurchaseFrame(player, Assault, "redbean").Code);
        Assert.Equal("ERR_FRAME_NOT_FREE", TransactionService.PurchaseFrame(player, Firecat, "free").Code);
        Assert.Equal(99u, player.CharacterEntity.RedBeans);
        Assert.DoesNotContain(Firecat, inventory.GetLoadoutChassisIds());
    }

    [Fact]
    public void Frame_PurchasedWithTenPilotTokens()
    {
        var (player, inventory) = NewCharacter(0x7773_0000_0000_0100ul);
        inventory.SetResource(StoreCatalog.PilotTokenSdbId, 12);

        Assert.True(TransactionService.PurchaseFrame(player, Tigerclaw, "battleframe_token").Success);
        Assert.Equal(2u, inventory.GetResourceQuantity(StoreCatalog.PilotTokenSdbId));
        Assert.Contains(Tigerclaw, inventory.GetLoadoutChassisIds());
    }

    [Fact]
    public void InventoryExpansions_AreBoughtInOrder_AtGuidePrices()
    {
        var (player, _) = NewCharacter(0x7774_0000_0000_0100ul);
        player.CharacterEntity!.SetRedBeans(30);
        var products = StoreCatalog.InventoryExpansions();
        Assert.Equal([5u, 10u, 15u, 25u, 25u, 25u, 25u, 25u, 25u, 25u], products.Select(p => p.Amount).ToArray());

        Assert.Equal("ERR_EXPANSION_ORDER", TransactionService.TradePurchase(player, products[1].Id, products[1].PriceId).Code);
        Assert.True(TransactionService.TradePurchase(player, products[0].Id, products[0].PriceId).Success);
        Assert.True(TransactionService.TradePurchase(player, products[1].Id, products[1].PriceId).Success);
        Assert.Equal(15u, player.CharacterEntity.RedBeans);
        Assert.Equal(2, player.CharacterEntity.Unlocks[StoreCatalog.InventoryExpansionUnlockGroup].Count);
        Assert.Equal("ERR_PRODUCT_UNKNOWN", TransactionService.TradePurchase(player, 424242, 1).Code);
        Assert.Equal("ERR_PRODUCT_UNKNOWN", TransactionService.TradePurchase(player, products[2].Id, 99).Code);
    }

    [Fact]
    public void PerkRespec_CostsOneRedBean_AndIsRecorded()
    {
        var (player, _) = NewCharacter(0x7775_0000_0000_0100ul);
        player.CharacterEntity!.SetRedBeans(1);

        Assert.True(TransactionService.TradePurchase(player, StoreCatalog.PerkRespecProductId, StoreCatalog.PerkRespecProductId).Success);
        Assert.Equal(0u, player.CharacterEntity.RedBeans);
        Assert.Equal(1u, EconomyLedger.Get(player.CharacterId).PerkRespecsPurchased);
        Assert.False(TransactionService.TradePurchase(player, StoreCatalog.PerkRespecProductId, 0).Success);
    }

    [Fact]
    public void CrystiteToCredits_HundredToOne_WithDailyAllowance()
    {
        var (player, inventory) = NewCharacter(0x7776_0000_0000_0100ul);
        inventory.SetResource(StoreCatalog.CrystiteSdbId, 200_000);
        inventory.SetResource(StoreCatalog.CreditsSdbId, 0);
        var day = new DateTime(2026, 9, 28, 12, 0, 0, DateTimeKind.Utc);

        var first = TransactionService.ConvertCrystite(player, 10, 30101, 1000, day);
        Assert.True(first.Success, first.Message);
        Assert.Equal(10, first.Values!["quantity"]);
        Assert.Equal(990, first.Values["remaining"]); // CurrencyExchange.lua example
        Assert.Equal(10u, inventory.GetResourceQuantity(StoreCatalog.CreditsSdbId));
        Assert.Equal(199_000u, inventory.GetResourceQuantity(StoreCatalog.CrystiteSdbId));

        Assert.Equal("ERR_EXCHANGE_QUANTITY", TransactionService.ConvertCrystite(player, 10, 30101, 150, day).Code);
        Assert.Equal("ERR_EXCHANGE_PAIR", TransactionService.ConvertCrystite(player, 30101, 10, 100, day).Code);
        Assert.Equal("ERR_EXCHANGE_LIMIT", TransactionService.ConvertCrystite(player, 10, 30101, 99_100, day).Code);
        Assert.True(TransactionService.ConvertCrystite(player, 10, 30101, 99_000, day).Success);
        Assert.Equal("ERR_EXCHANGE_LIMIT", TransactionService.ConvertCrystite(player, 10, 30101, 100, day).Code);

        // The allowance resets at 00:00 UTC.
        var next = TransactionService.ConvertCrystite(player, 10, 30101, 100, day.AddDays(1).Date);
        Assert.True(next.Success);
        Assert.Equal(999, next.Values!["remaining"]);
    }

    [Fact]
    public void Bridge_CarriesStoreActions()
    {
        var (player, inventory) = NewCharacter(0x7777_1000_0000_0100ul);
        inventory.SetResource(StoreCatalog.CrystiteSdbId, 500);
        var reply = TransactionBridge.Handle(new TransactionBridgeRequest { RequestId = "x", Action = "currency_convert", CharacterId = player.CharacterId, FromSdbId = 10, ToSdbId = 30101, Amount = 500 }, [player]);
        Assert.True(reply.Success, reply.Message);
        Assert.Equal(5, reply.Values!["quantity"]);

        player.CharacterEntity!.SetRedBeans(100);
        Assert.True(TransactionBridge.Handle(new TransactionBridgeRequest { RequestId = "y", Action = "purchase_frame", CharacterId = player.CharacterId, FrameId = Firecat, Currency = "redbean" }, [player]).Success);
    }
}

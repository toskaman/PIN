using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.Transactions;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Economy;

[Collection("StaticDB")]
public sealed class LiveCurrencyTests
{
    public LiveCurrencyTests() => _ = AuditSdb.Raw;

    private static TestPlayer NewPlayer()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { CharacterId = 0x6600, PlayerId = 0x6600 };
        var character = new CharacterEntity(shard, 0x6600) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);
        return player;
    }

    [Fact]
    public void Credits_DebitNeverGoesNegative()
    {
        var p = NewPlayer();
        p.Inventory.SetResource(TransactionService.CreditsSdbId, 500);
        Assert.True(TransactionService.AdjustCurrency(p, "credits", -200).Success);
        Assert.Equal("CURRENCY_EXCHANGE_BAD_CREDITS", TransactionService.AdjustCurrency(p, "credits", -301).Code);
        Assert.Equal(300u, p.Inventory.GetResourceQuantity(TransactionService.CreditsSdbId));
        Assert.True(TransactionService.AdjustCurrency(p, "credits", 50).Success);
        Assert.Equal(350u, p.Inventory.GetResourceQuantity(TransactionService.CreditsSdbId));
    }

    [Fact]
    public void RedBeans_FollowTheSavedBalance_NotAHardcodedWallet()
    {
        var p = NewPlayer();
        p.CharacterEntity!.SetRedBeans(120);
        Assert.Equal(120u, p.CharacterEntity.RedBeans);
        Assert.Equal("CURRENCY_EXCHANGE_BAD_REDBEANS", TransactionService.AdjustCurrency(p, "redbeans", -121).Code);
        Assert.True(TransactionService.AdjustCurrency(p, "redbeans", -20).Success);
        Assert.Equal(100u, p.CharacterEntity.RedBeans);
        Assert.Equal("ERR_CURRENCY_INVALID", TransactionService.AdjustCurrency(p, "gold", 5).Code);
    }
}

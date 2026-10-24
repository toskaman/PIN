using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WebHost.ClientApi.Services;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>Release gate 2026-09-28: escrowed Red Bean exchange order book.</summary>
public sealed class RbExchangeBookTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"PIN_rbbook_{Guid.NewGuid():N}.json");
    private readonly FakeLedger _ledger = new();
    private const ulong Alice = 0xA100, Bob = 0xB200, Carol = 0xC300;

    public RbExchangeBookTests()
    {
        _ledger.Set(Alice, "redbeans", 1000);
        _ledger.Set(Bob, "credits", 1_000_000);
        _ledger.Set(Carol, "credits", 50_000);
    }

    public void Dispose() => File.Delete(_path);

    private RbExchangeBook Book() => new(_ledger, _path);

    [Fact]
    public void SellOrder_EscrowsRedBeans_AndCancelRefundsOnlyRemainder()
    {
        var r = Book().Post(Alice, "sell", 100, 200);
        Assert.True(r.Success);
        Assert.Equal(900, _ledger.Get(Alice, "redbeans"));
        Assert.Single(Book().ActiveFor(Alice));

        var c = Book().Cancel(Alice, r.Order!.Id);
        Assert.True(c.Success);
        Assert.Equal(1000, _ledger.Get(Alice, "redbeans"));
        Assert.Empty(Book().ActiveFor(Alice));
        Assert.Equal(RbExchangeBook.StatusCancelled, Book().HistoryFor(Alice).Single().Status);
        Assert.False(Book().Cancel(Alice, r.Order.Id).Success); // no double refund
    }

    [Fact]
    public void MatchingBuy_TradesAtRestingPrice_AndRefundsOverbid()
    {
        Book().Post(Alice, "sell", 100, 200);
        var buy = Book().Post(Bob, "buy", 60, 300);
        Assert.True(buy.Success);

        // Bob paid 60 × 200 (resting price), escrow of 60 × 300 released the rest.
        Assert.Equal(1_000_000 - 12_000, _ledger.Get(Bob, "credits"));
        Assert.Equal(60, _ledger.Get(Bob, "redbeans"));
        Assert.Equal(12_000, _ledger.Get(Alice, "credits"));
        Assert.Equal(40, Book().ActiveFor(Alice).Single().RbRemaining);
        Assert.Equal(RbExchangeBook.StatusCompleted, Book().HistoryFor(Bob).Single().Status);
    }

    [Fact]
    public void MatchingSell_FillsBestBuyFirst_PartialRestsOnBook()
    {
        Book().Post(Carol, "buy", 50, 150);
        Book().Post(Bob, "buy", 50, 250);
        var sell = Book().Post(Alice, "sell", 80, 150);

        Assert.True(sell.Success);
        Assert.Equal(50, _ledger.Get(Bob, "redbeans"));   // best price first
        Assert.Equal(30, _ledger.Get(Carol, "redbeans"));
        Assert.Equal((50 * 250) + (30 * 150), _ledger.Get(Alice, "credits"));
        Assert.Equal(20, Book().ActiveFor(Carol).Single().RbRemaining);

        // Carol cancels: gets back the credits for her 20 unfilled beans.
        long before = _ledger.Get(Carol, "credits");
        Book().Cancel(Carol, Book().ActiveFor(Carol).Single().Id);
        Assert.Equal(before + (20 * 150), _ledger.Get(Carol, "credits"));
    }

    [Theory]
    [InlineData("sell", 10, 99)]
    [InlineData("sell", 10, 501)]
    [InlineData("gift", 10, 200)]
    [InlineData("sell", 0, 200)]
    [InlineData("sell", 5000, 200)] // Alice has only 1000 Red Beans
    [InlineData("buy", 10, 200)]    // Alice has no Credits
    public void InvalidOrUnfundedOrders_ChangeNothing(string op, long rb, long ppu)
    {
        var r = Book().Post(Alice, op, rb, ppu);
        Assert.False(r.Success);
        Assert.Equal(1000, _ledger.Get(Alice, "redbeans"));
        Assert.Equal(0, _ledger.Get(Alice, "credits"));
        Assert.Empty(Book().ActiveFor(Alice));
    }

    [Fact]
    public void OwnOrders_DoNotMatchEachOther()
    {
        _ledger.Set(Alice, "credits", 100_000);
        Book().Post(Alice, "sell", 10, 200);
        Book().Post(Alice, "buy", 10, 300);
        Assert.Equal(2, Book().ActiveFor(Alice).Count);
    }

    [Fact]
    public void FailedPayout_IsKeptAndRetriedOnce()
    {
        Book().Post(Alice, "sell", 10, 200);
        _ledger.FailCreditsFor = Alice;
        Book().Post(Bob, "buy", 10, 200);
        Assert.Equal(0, _ledger.Get(Alice, "credits"));
        Assert.Equal(1, Book().PendingPayouts);

        _ledger.FailCreditsFor = 0;
        Book().Post(Bob, "buy", 1, 100); // any book operation retries pending payouts
        Book().Rates();
        Book().Post(Bob, "buy", 1, 100);
        Assert.Equal(2000, _ledger.Get(Alice, "credits"));
        Assert.Equal(0, Book().PendingPayouts);
    }

    [Fact]
    public void Rates_AggregateActiveOrdersPerPrice()
    {
        _ledger.Set(Carol, "redbeans", 100);
        Book().Post(Alice, "sell", 10, 300);
        Book().Post(Carol, "sell", 5, 300);
        Book().Post(Alice, "sell", 7, 400);
        var json = System.Text.Json.JsonSerializer.Serialize(Book().Rates());
        Assert.Contains("{\"rb\":15,\"price_per_unit\":300}", json);
        Assert.Contains("{\"rb\":7,\"price_per_unit\":400}", json);
    }

    private sealed class FakeLedger : ICurrencyLedger
    {
        private readonly Dictionary<(ulong, string), long> _balances = new();

        public ulong FailCreditsFor { get; set; }

        public void Set(ulong id, string c, long v) => _balances[(id, c)] = v;

        public long Get(ulong id, string c) => _balances.GetValueOrDefault((id, c));

        public TransactionBridgeReply Adjust(ulong id, string currency, long delta)
        {
            if (currency is not ("redbeans" or "credits" or "crystite"))
            {
                return new TransactionBridgeReply { Success = false, Code = "ERR_CURRENCY_INVALID" };
            }

            if (delta > 0 && id == FailCreditsFor)
            {
                return new TransactionBridgeReply { Success = false, Code = "ERR_GAME_SERVER_TIMEOUT" };
            }

            var next = Get(id, currency) + delta;
            if (next < 0)
            {
                return new TransactionBridgeReply { Success = false, Code = currency == "credits" ? "CURRENCY_EXCHANGE_BAD_CREDITS" : "CURRENCY_EXCHANGE_BAD_REDBEANS" };
            }

            Set(id, currency, next);
            return new TransactionBridgeReply { Success = true, Code = "OK" };
        }
    }
}

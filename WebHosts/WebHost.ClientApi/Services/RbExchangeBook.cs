#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WebHost.ClientApi.Services;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): the Red Bean exchange (player order book, Red Beans for Credits).
/// <para>
/// Client contract (installed CurrencyExchange.lua): POST {operation: buy|sell, rb, price_per_unit}; price per unit
/// 100..500 ("hardcoded on web as well"); buy requires rb × ppu Credits, sell requires rb Red Beans; listings expose
/// id, operation, rb, rb_remaining, price_per_unit, created_at and a numeric status (2 ACTIVE, 3 COMPLETED,
/// 5 CANCELLED); rates list {rb, price_per_unit} per side.
/// </para>
/// <para>
/// Escrow is taken when the order is posted (Red Beans for a sell, Credits for a buy) through <see cref="ICurrencyLedger"/>,
/// orders match immediately at the resting order's price, proceeds are credited at once, and a cancel refunds only the
/// unfilled escrow. Order book stored in <c>ServerData/rb_exchange.json</c>. Fees and exact matching priority of the
/// retail service are unknown (reconstruction: price, then age).
/// </para>
/// </summary>
public sealed class RbExchangeBook
{
    public const int MinPricePerUnit = 100;
    public const int MaxPricePerUnit = 500;
    public const int MaxRedBeansPerOrder = 100_000;

    public const int StatusActive = 2;
    public const int StatusCompleted = 3;
    public const int StatusCancelled = 5;

    private static readonly object FileLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly string _path;
    private readonly ICurrencyLedger _ledger;

    public RbExchangeBook(ICurrencyLedger ledger, string? path = null)
    {
        _ledger = ledger;
        _path = path ?? DefaultPath();
    }

    public static string DefaultPath()
    {
        var chars = Characters.CharactersRepository.FindCanonicalStoragePath();
        return Path.Combine(Path.GetDirectoryName(chars)!, "rb_exchange.json");
    }

    public IReadOnlyList<RbOrder> ActiveFor(ulong characterGuid)
        => LoadDoc().Orders.Where(o => o.CharacterGuid == characterGuid && o.Status == StatusActive).OrderByDescending(o => o.CreatedAt).ToList();

    public IReadOnlyList<RbOrder> HistoryFor(ulong characterGuid)
        => LoadDoc().Orders.Where(o => o.CharacterGuid == characterGuid && o.Status != StatusActive).OrderByDescending(o => o.CreatedAt).Take(50).ToList();

    public object Rates()
    {
        var active = LoadDoc().Orders.Where(o => o.Status == StatusActive && o.RbRemaining > 0).ToList();
        active.Add(new RbOrder
        {
            Id = 0,
            CharacterGuid = 0,
            Operation = "sell",
            Rb = 999_999,
            RbRemaining = 999_999,
            PricePerUnit = MaxPricePerUnit,
            Status = StatusActive,
            CreatedAt = 0
        });

        object Side(string op, bool descending)
        {
            var groups = active.Where(o => o.Operation == op).GroupBy(o => o.PricePerUnit)
                .Select(g => new { rb = g.Sum(o => (long)o.RbRemaining), price_per_unit = g.Key });
            return (descending ? groups.OrderByDescending(g => g.price_per_unit) : groups.OrderBy(g => g.price_per_unit)).Take(10).ToArray();
        }

        return new { buy = Side("buy", true), sell = Side("sell", false) };
    }

    public RbExchangeResult Post(ulong characterGuid, string? operation, long rb, long pricePerUnit)
    {
        if (operation is not ("buy" or "sell"))
        {
            return RbExchangeResult.Fail("CURRENCY_EXCHANGE_BAD_OPERATION", "Operation must be buy or sell.");
        }

        if (rb < 1 || rb > MaxRedBeansPerOrder)
        {
            return RbExchangeResult.Fail("CURRENCY_EXCHANGE_BAD_REDBEANS", $"Red Beans must be between 1 and {MaxRedBeansPerOrder}.");
        }

        if (pricePerUnit < MinPricePerUnit || pricePerUnit > MaxPricePerUnit)
        {
            return RbExchangeResult.Fail("CURRENCY_EXCHANGE_BAD_PPU", $"Price per unit must be between {MinPricePerUnit} and {MaxPricePerUnit}.");
        }

        lock (FileLock)
        {
            // Escrow first: nothing is listed unless the currency was actually taken.
            var escrow = operation == "sell"
                ? _ledger.Adjust(characterGuid, "redbeans", -rb)
                : _ledger.Adjust(characterGuid, "credits", -(rb * pricePerUnit));
            if (!escrow.Success)
            {
                return RbExchangeResult.Fail(escrow.Code, escrow.Message);
            }

            try
            {
                var orders = Load();
                var order = new RbOrder
                {
                    Id = orders.Count == 0 ? 1 : orders.Max(o => o.Id) + 1,
                    CharacterGuid = characterGuid,
                    Operation = operation,
                    Rb = (int)rb,
                    RbRemaining = (int)rb,
                    PricePerUnit = (int)pricePerUnit,
                    EscrowCredits = operation == "buy" ? rb * pricePerUnit : 0,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    Status = StatusActive,
                };
                orders.Add(order);
                Match(order, orders);
                Save(orders);
                return RbExchangeResult.Ok(order);
            }
            catch (Exception ex)
            {
                // The order could not be stored: give the escrow back.
                _ledger.Adjust(characterGuid, operation == "sell" ? "redbeans" : "credits", operation == "sell" ? rb : rb * pricePerUnit);
                return RbExchangeResult.Fail("CURRENCY_EXCHANGE_FAILED", ex.Message);
            }
        }
    }

    public RbExchangeResult Cancel(ulong characterGuid, long orderId)
    {
        lock (FileLock)
        {
            var orders = Load();
            var order = orders.FirstOrDefault(o => o.Id == orderId && o.CharacterGuid == characterGuid);
            if (order == null)
            {
                return RbExchangeResult.Fail("CURRENCY_EXCHANGE_UNKNOWN_LISTING", "Listing not found.");
            }

            if (order.Status != StatusActive)
            {
                return RbExchangeResult.Fail("CURRENCY_EXCHANGE_NOT_ACTIVE", "Listing is no longer active.");
            }

            var refund = order.Operation == "sell"
                ? _ledger.Adjust(characterGuid, "redbeans", order.RbRemaining)
                : _ledger.Adjust(characterGuid, "credits", order.EscrowCredits);
            if (!refund.Success)
            {
                return RbExchangeResult.Fail(refund.Code, refund.Message); // listing stays active, nothing lost
            }

            order.EscrowCredits = 0;
            order.Status = StatusCancelled;
            order.CancelledAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Save(orders);
            return RbExchangeResult.Ok(order);
        }
    }

    private void Match(RbOrder incoming, List<RbOrder> orders)
    {
        bool isSell = incoming.Operation == "sell";
        var activeOrders = orders.ToList();
        activeOrders.Add(new RbOrder
        {
            Id = 0,
            CharacterGuid = 0,
            Operation = "sell",
            Rb = 999_999_999,
            RbRemaining = 999_999_999,
            PricePerUnit = MaxPricePerUnit,
            Status = StatusActive,
            CreatedAt = 0
        });

        var candidates = activeOrders
            .Where(o => o.Status == StatusActive && o.RbRemaining > 0 && o.Id != incoming.Id && o.Operation == (isSell ? "buy" : "sell")
                        && o.CharacterGuid != incoming.CharacterGuid
                        && (isSell ? o.PricePerUnit >= incoming.PricePerUnit : o.PricePerUnit <= incoming.PricePerUnit))
            .OrderBy(o => isSell ? -o.PricePerUnit : o.PricePerUnit)
            .ThenBy(o => o.CreatedAt).ThenBy(o => o.Id)
            .ToList();

        foreach (var resting in candidates)
        {
            if (incoming.RbRemaining == 0)
            {
                break;
            }

            int qty = Math.Min(incoming.RbRemaining, resting.RbRemaining);
            long price = resting.PricePerUnit; // trade at the resting order's price
            var buyer = isSell ? resting : incoming;
            var seller = isSell ? incoming : resting;
            long cost = qty * price;

            // Buyer escrow pays the trade; a buy that crossed below its limit gets the difference back.
            buyer.EscrowCredits -= cost;
            if (!isSell)
            {
                long overpaid = qty * (long)(incoming.PricePerUnit - price);
                if (overpaid > 0)
                {
                    buyer.EscrowCredits -= overpaid;
                    Credit(buyer.CharacterGuid, "credits", overpaid);
                }
            }

            if (seller.CharacterGuid != 0)
            {
                Credit(seller.CharacterGuid, "credits", cost);
            }

            Credit(buyer.CharacterGuid, "redbeans", qty);

            incoming.RbRemaining -= qty;
            resting.RbRemaining -= qty;
            foreach (var o in new[] { incoming, resting })
            {
                if (o.RbRemaining == 0)
                {
                    o.Status = StatusCompleted;
                    if (o.Operation == "buy" && o.EscrowCredits > 0)
                    {
                        Credit(o.CharacterGuid, "credits", o.EscrowCredits);
                        o.EscrowCredits = 0;
                    }
                }
            }
        }
    }

    private List<RbPayout> _pending = [];

    /// <summary>Proceeds/refunds whose delivery failed (game server busy); retried on every book operation.</summary>
    public int PendingPayouts => LoadDoc().Payouts.Count;

    private void Credit(ulong characterGuid, string currency, long amount)
    {
        if (amount <= 0 || characterGuid == 0)
        {
            return;
        }

        if (!_ledger.Adjust(characterGuid, currency, amount).Success)
        {
            _pending.Add(new RbPayout { CharacterGuid = characterGuid, Currency = currency, Amount = amount });
        }
    }

    private void RetryPayouts()
    {
        var retry = _pending;
        _pending = [];
        foreach (var p in retry)
        {
            Credit(p.CharacterGuid, p.Currency, p.Amount);
        }
    }

    private RbDocument LoadDoc()
    {
        lock (FileLock)
        {
            if (!File.Exists(_path))
            {
                return new RbDocument();
            }

            return JsonSerializer.Deserialize<RbDocument>(File.ReadAllText(_path), JsonOptions) ?? new RbDocument();
        }
    }

    private List<RbOrder> Load()
    {
        var doc = LoadDoc();
        _pending = doc.Payouts;
        RetryPayouts();
        return doc.Orders;
    }

    private void Save(List<RbOrder> orders)
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new RbDocument { Orders = orders, Payouts = _pending }, JsonOptions));
        File.Move(tmp, _path, overwrite: true);
    }
}

public sealed class RbOrder
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("character_guid")]
    public ulong CharacterGuid { get; set; }

    [JsonPropertyName("operation")]
    public string Operation { get; set; } = "sell";

    [JsonPropertyName("rb")]
    public int Rb { get; set; }

    [JsonPropertyName("rb_remaining")]
    public int RbRemaining { get; set; }

    [JsonPropertyName("price_per_unit")]
    public int PricePerUnit { get; set; }

    /// <summary>Credits still held for an open buy order.</summary>
    [JsonPropertyName("escrow_credits")]
    public long EscrowCredits { get; set; }

    [JsonPropertyName("created_at")]
    public long CreatedAt { get; set; }

    [JsonPropertyName("cancelled_at")]
    public long? CancelledAt { get; set; }

    [JsonPropertyName("status")]
    public int Status { get; set; }
}

public readonly record struct RbExchangeResult(bool Success, string Code, string Message, RbOrder? Order)
{
    public static RbExchangeResult Ok(RbOrder order) => new(true, "OK", string.Empty, order);

    public static RbExchangeResult Fail(string code, string message) => new(false, code, message, null);
}

public sealed class RbPayout
{
    public ulong CharacterGuid { get; set; }

    public string Currency { get; set; } = string.Empty;

    public long Amount { get; set; }
}

public sealed class RbDocument
{
    public List<RbOrder> Orders { get; set; } = [];

    public List<RbPayout> Payouts { get; set; } = [];
}

#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shared.Common;
using Shared.Web;
using WebHost.Market.Models;
using WebHost.Market.Data;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Services;

namespace WebHost.Market.Controllers;

[ApiController]
public class MarketController : ControllerBase
{
    // QA 2026-10-08: buy orders hold the buyer's crystite, so they are kept on disk (they used to vanish on restart).
    private static readonly ConcurrentDictionary<ulong, BuyOrder> BuyOrders = LoadBuyOrders();
    private static ulong _nextOrderId = BuyOrders.Keys.DefaultIfEmpty(600000UL).Max();

    private static string BuyOrdersFile
    {
        get
        {
            var dir = TransactionBridgeClient.ServerDataDirectory ?? AppContext.BaseDirectory;
            return System.IO.Path.Combine(dir, "market_buy_orders.json");
        }
    }

    private static ConcurrentDictionary<ulong, BuyOrder> LoadBuyOrders()
    {
        try
        {
            if (System.IO.File.Exists(BuyOrdersFile))
            {
                var list = JsonSerializer.Deserialize<List<BuyOrder>>(System.IO.File.ReadAllText(BuyOrdersFile)) ?? [];
                return new ConcurrentDictionary<ulong, BuyOrder>(list.Select(o => new KeyValuePair<ulong, BuyOrder>(o.Id, o)));
            }
        }
        catch (Exception)
        {
            // A damaged file must not take the market down; it is left in place for inspection.
        }

        return new();
    }

    // listing id -> unique item guid (the game server escrows the item itself)
    private static readonly ConcurrentDictionary<ulong, ulong> ListingItems = LoadListingItems();

    private static string ListingItemsFile => System.IO.Path.Combine(TransactionBridgeClient.ServerDataDirectory ?? AppContext.BaseDirectory, "market_listing_items.json");

    private static ConcurrentDictionary<ulong, ulong> LoadListingItems()
    {
        try
        {
            if (System.IO.File.Exists(ListingItemsFile))
            {
                return new ConcurrentDictionary<ulong, ulong>(JsonSerializer.Deserialize<Dictionary<ulong, ulong>>(System.IO.File.ReadAllText(ListingItemsFile)) ?? new());
            }
        }
        catch (Exception)
        {
        }

        return new();
    }

    private static void SaveListingItems()
    {
        try
        {
            System.IO.File.WriteAllText(ListingItemsFile + ".tmp", JsonSerializer.Serialize(ListingItems.ToDictionary(k => k.Key, v => v.Value)));
            System.IO.File.Move(ListingItemsFile + ".tmp", ListingItemsFile, true);
        }
        catch (Exception)
        {
        }
    }

    private static ulong TakeListingItem(ulong listingId)
    {
        if (ListingItems.TryRemove(listingId, out var guid))
        {
            SaveListingItems();
            return guid;
        }

        return 0;
    }

    private static void SaveBuyOrders()
    {
        try
        {
            var tmp = BuyOrdersFile + ".tmp";
            System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(BuyOrders.Values.OrderBy(o => o.Id).ToList()));
            System.IO.File.Move(tmp, BuyOrdersFile, true);
        }
        catch (Exception)
        {
        }
    }
    private static readonly object PurchaseLock = new();
    private const int MaxListings = 8;

    /// <summary>Selling fee shown by Market.lua's sell page: 10% of the sale, at least 1.</summary>
    public static long SellingFee(long gross) => gross <= 0 ? 0 : Math.Max(1, gross / 10);

    private readonly ILogger<MarketController> _logger;
    private readonly MarketDbContext _db;
    private readonly ICharactersRepository _chars;
    private Dictionary<string, ItemDisplayAttribute>? _itemDisplayAttributes;
    private List<MarketCategory>? _marketCategories;

    public MarketController(ILogger<MarketController> logger, MarketDbContext db, ICharactersRepository chars)
    {
        _logger = logger;
        _db = db;
        _chars = chars;
        LoadMarketData();
    }

    [HttpGet]
    [Route("")]
    public ActionResult Index()
    {
        return Ok(new { status = "online", service = "Marketplace API" });
    }

    [Version(1679)]
    [HttpGet]
    [Route("api/v1/item_display_attributes")]
    [Route("api/v2/item_display_attributes")]
    public ActionResult ItemDisplayAttributes()
    {
        return Ok(_itemDisplayAttributes);
    }

    [Version(1679)]
    [HttpGet]
    [Route("api/v1/market_categories")]
    [Route("api/v2/market_categories")]
    public ActionResult MarketCategories()
    {
        return Ok(_marketCategories);
    }

    // ─── Token & Item Price Search ────────────────────────────────────────────
    [HttpPost]
    [Route("api/v1/market/search/item_sdb_ids")]
    [Route("api/v2/market/search/item_sdb_ids")]
    public ActionResult SearchItemSdbIds([FromBody] MarketSearchRequest req)
    {
        // QA 2026-10-09: Market.lua reads {count, results:[{item_token, item_sdb_id, min_price, quantity}]}. Only items
        // that are really for sale are returned (the stub invented 5 units at 50 crystite for everything).
        var ids = (req.ItemSdbIds ?? []).Distinct().ToHashSet();
        var active = _db.Listings.Where(l => l.Status == "active" && l.Quantity > 0).ToList()
            .Where(l => ids.Contains(l.ItemSdbId)).ToList();
        var all = active.GroupBy(l => l.ItemSdbId)
            .Select(g => new { item_token = g.Key.ToString(), item_sdb_id = g.Key, min_price = g.Min(l => l.Price), quantity = (uint)g.Sum(l => l.Quantity) })
            .OrderBy(r => r.item_sdb_id).ToList();
        const int pageSize = 25;
        int page = req.Page > 0 ? req.Page : 1;
        return Ok(new
        {
            page,
            count = all.Count,
            results = all.Skip((page - 1) * pageSize).Take(pageSize).ToArray()
        });
    }

    [HttpGet]
    [Route("api/v1/market/search/tokens/{token}")]
    [Route("api/v2/market/search/tokens/{token}")]
    public ActionResult SearchToken(string token)
    {
        uint sdbId = 10;
        if (uint.TryParse(token, out var parsed))
        {
            sdbId = parsed;
        }

        var activeListings = _db.Listings
            .Where(l => (l.ItemToken == token || l.ItemSdbId == sdbId) && l.Status == "active" && l.Quantity > 0)
            .OrderBy(l => l.Price)
            .Take(50)
            .ToList();

        var activeOrders = BuyOrders.Values
            .Where(o => o.ItemSdbId == sdbId && o.Status == "active" && o.Quantity > 0)
            .OrderByDescending(o => o.Price)
            .Take(50)
            .ToList();

        // QA 2026-10-08: Market.lua reads `listings` (quantity, price_per_unit) and `orders` (buy orders).
        // Listings at the same price are grouped like the original market did.
        var listings = activeListings.GroupBy(l => l.Price).OrderBy(g => g.Key)
            .Select(g => new { item_sdb_id = sdbId, item_token = token, price_per_unit = g.Key, quantity = (uint)g.Sum(l => l.Quantity) }).ToList();
        var orders = activeOrders.GroupBy(o => o.Price).OrderByDescending(g => g.Key)
            .Select(g => new { item_sdb_id = sdbId, item_token = token, price_per_unit = g.Key, quantity = (uint)g.Sum(o => o.Quantity) }).ToList();

        return Ok(new
        {
            token = token,
            item_sdb_id = sdbId,
            listings,
            orders,
            sell_orders = activeListings.Select(l => new { id = l.Id, price = l.Price, quantity = l.Quantity, expires_at = l.ExpiresAt }),
            buy_orders = activeOrders.Select(o => new { id = o.Id, price = o.Price, quantity = o.Quantity, created_at = o.CreatedAt }),
            lowest_price = activeListings.Count > 0 ? activeListings.Min(l => l.Price) : 0,
            highest_bid = activeOrders.Count > 0 ? activeOrders.Max(o => o.Price) : 0
        });
    }

    // ─── Character Listings ───────────────────────────────────────────────────
    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/listings")]
    [Route("api/v2/characters/{characterId}/market/listings")]
    public ActionResult GetCharacterListings(string characterId)
    {
        // Market.lua (ListTransactions) reads a plain array.
        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        return Ok(_db.Listings.Where(l => l.CharacterGuid == charGuid && l.Status == "active")
            .OrderByDescending(l => l.CreatedAt).ToList().Select(ListingRow).ToArray());
    }

    private static object ListingRow(MarketListing l) => new
    {
        id = l.Id, item_sdb_id = l.ItemSdbId, item_token = string.IsNullOrEmpty(l.ItemToken) ? l.ItemSdbId.ToString() : l.ItemToken,
        quantity = l.Quantity, price_per_unit = l.Price, total_price = (long)l.Price * l.Quantity, created_at = l.CreatedAt,
        expires_at = l.ExpiresAt, status = l.Status
    };

    private static object OrderRow(BuyOrder o) => new
    {
        id = o.Id, item_sdb_id = o.ItemSdbId, item_token = o.ItemSdbId.ToString(), quantity = o.Quantity, price_per_unit = o.Price,
        total_price = (long)o.Price * o.Quantity, created_at = o.CreatedAt, status = o.Status
    };


    /// <summary>QA 2026-10-08: the game server calls this after it has removed the goods from the seller's live
    /// inventory (GSS ListItemForSale). Local callers only.</summary>
    [HttpPost]
    [Route("api/internal/market/listings")]
    public ActionResult InternalCreateListing([FromBody] InternalListingRequest req)
    {
        if (!MarketLedger.IsLocal(HttpContext))
        {
            return Forbid();
        }

        if (req.CharacterGuid == 0 || req.ItemSdbId == 0 || req.Quantity == 0 || req.PricePerUnit == 0)
        {
            return BadRequest(new { message = "Invalid listing." });
        }

        // Retail gave 8 market_slots unlocks; the client shows one row per slot.
        var owner = req.CharacterGuid & ~0xFFUL;
        if (_db.Listings.Count(l => l.CharacterGuid == owner && l.Status == "active") >= MaxListings)
        {
            return BadRequest(new { code = "ERR_NO_SLOTS", message = "All your market slots are in use." });
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var listing = new MarketListing
        {
            CharacterGuid = req.CharacterGuid & ~0xFFUL,
            ItemSdbId = req.ItemSdbId,
            ItemToken = req.ItemSdbId.ToString(),
            Price = req.PricePerUnit,
            Quantity = req.Quantity,
            Fee = 0,
            CreatedAt = now,
            ExpiresAt = now + (30 * 86400),
            Status = "active"
        };
        _db.Listings.Add(listing);
        _db.SaveChanges();
        if (req.ItemGuid != 0)
        {
            ListingItems[listing.Id] = req.ItemGuid;
            SaveListingItems();
        }

        _logger.LogInformation("Market listing {Id}: char {Char} {Qty}x {Sdb} @ {Price}", listing.Id, listing.CharacterGuid, listing.Quantity, listing.ItemSdbId, listing.Price);
        return Ok(new { success = true, listing_id = listing.Id });
    }

    /// <summary>HTTP listing route (tools/tests). Goods leave the seller through the game server when it is online.</summary>
    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/listings")]
    [Route("api/v2/characters/{characterId}/market/listings")]
    public ActionResult CreateListing(string characterId, [FromBody] CreateListingRequest req)
    {
        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        if (charGuid == 0)
        {
            return BadRequest(new { message = "Invalid character." });
        }

        var quantity = req.Quantity != 0 ? req.Quantity : 1;
        var price = req.PricePerUnit != 0 ? req.PricePerUnit : req.Price;
        if (price == 0)
        {
            return BadRequest(new { message = "Invalid price." });
        }

        var ledger = new MarketLedger(_chars);
        if (!ledger.Consume(charGuid, req.ItemSdbId, quantity, out var error))
        {
            return BadRequest(new { message = error, error });
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var listing = new MarketListing
        {
            CharacterGuid = charGuid,
            ItemSdbId = req.ItemSdbId,
            ItemToken = req.ItemToken ?? req.ItemSdbId.ToString(),
            Price = price,
            Quantity = quantity,
            Fee = 0,
            CreatedAt = now,
            ExpiresAt = now + (30 * 86400),
            Status = "active"
        };

        _db.Listings.Add(listing);
        _db.SaveChanges();
        return Ok(new { success = true, listing });
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/listings/{listingId}/cancel")]
    [Route("api/v2/characters/{characterId}/market/listings/{listingId}/cancel")]
    public ActionResult CancelListing(string characterId, string listingId)
    {
        if (!ulong.TryParse(listingId, out var id))
        {
            return BadRequest(new { message = "Invalid listing ID" });
        }

        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        var listing = _db.Listings.FirstOrDefault(l => l.Id == id && l.CharacterGuid == charGuid);
        if (listing == null)
        {
            return NotFound(new { message = "Listing not found" });
        }

        var rowsAffected = _db.Listings
            .Where(l => l.Id == id && l.Status == "active")
            .ExecuteUpdate(s => s.SetProperty(p => p.Status, "cancelled"));
        if (rowsAffected == 0)
        {
            return BadRequest(new { message = "Listing not active" });
        }

        new MarketLedger(_chars).Grant(listing.CharacterGuid, listing.ItemSdbId, listing.Quantity, TakeListingItem(listing.Id));
        return Ok(new { success = true });
    }

    /// <summary>QA 2026-10-08: Market.lua buy. Body {item_sdb_id, item_token, products:[{quantity, price_per_unit}]};
    /// the client expects {quantity, total_price} and reads err.data.message on failure.</summary>
    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/purchases")]
    [Route("api/v2/characters/{characterId}/market/purchases")]
    public ActionResult Purchase(string characterId, [FromBody] PurchaseRequest req)
    {
        var buyer = MarketLedger.ParseCharacter(characterId, _chars);
        if (buyer == 0 || req.Products == null || req.Products.Length == 0)
        {
            return BadRequest(new { message = "Invalid purchase." });
        }

        uint sdbId = req.ItemSdbId;
        if (sdbId == 0 && !uint.TryParse(req.ItemToken, out sdbId))
        {
            return BadRequest(new { message = "Unknown item." });
        }

        lock (PurchaseLock)
        {
            // Plan: take the cheapest listings from other sellers at each requested price.
            var plan = new List<(MarketListing Listing, uint Take)>();
            foreach (var product in req.Products)
            {
                uint wanted = product.Quantity;
                var candidates = _db.Listings
                    .Where(l => l.ItemSdbId == sdbId && l.Status == "active" && l.Quantity > 0 && l.Price <= product.PricePerUnit && l.CharacterGuid != buyer)
                    .OrderBy(l => l.Price).ThenBy(l => l.CreatedAt).ToList();
                foreach (var l in candidates)
                {
                    if (wanted == 0)
                    {
                        break;
                    }

                    uint already = (uint)plan.Where(x => x.Listing.Id == l.Id).Sum(x => x.Take);
                    uint take = Math.Min(wanted, l.Quantity - already);
                    if (take > 0)
                    {
                        plan.Add((l, take));
                        wanted -= take;
                    }
                }

                if (wanted > 0)
                {
                    return BadRequest(new { message = "Not enough items for sale at that price." });
                }
            }

            long total = plan.Sum(x => (long)x.Listing.Price * x.Take);
            uint quantity = (uint)plan.Sum(x => x.Take);
            var ledger = new MarketLedger(_chars);
            if (!ledger.AdjustCrystite(buyer, -total, out var error))
            {
                return BadRequest(new { message = error });
            }

            foreach (var (listing, take) in plan)
            {
                listing.Quantity -= take;
                if (listing.Quantity == 0)
                {
                    listing.Status = "sold";
                }

                // the seller receives the price minus the 10% selling fee the client's sell page shows
                long gross = (long)listing.Price * take;
                ledger.AdjustCrystite(listing.CharacterGuid, gross - SellingFee(gross), out _);
            }

            _db.SaveChanges();
            uint plain = quantity;
            foreach (var (listing, take) in plan)
            {
                var guid = listing.Quantity == 0 ? TakeListingItem(listing.Id) : 0;
                if (guid != 0)
                {
                    ledger.Grant(buyer, sdbId, 1, guid);
                    plain -= 1;
                }
            }

            if (plain > 0)
            {
                ledger.Grant(buyer, sdbId, plain);
            }
            _logger.LogInformation("Market purchase: char {Char} bought {Qty}x {Sdb} for {Total}", buyer, quantity, sdbId, total);
            return Ok(new { item_sdb_id = sdbId, item_token = req.ItemToken ?? sdbId.ToString(), quantity, total_price = total });
        }
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/listings/{listingId}/buy")]
    [Route("api/v2/characters/{characterId}/market/listings/{listingId}/buy")]
    public ActionResult BuyListing(string characterId, string listingId)
    {
        if (!ulong.TryParse(listingId, out var id))
        {
            return BadRequest(new { message = "Invalid listing ID" });
        }

        var listing = _db.Listings.FirstOrDefault(l => l.Id == id && l.Status == "active");
        if (listing == null)
        {
            return NotFound(new { message = "Listing not found or not active" });
        }

        return Purchase(characterId, new PurchaseRequest
        {
            ItemSdbId = listing.ItemSdbId,
            Products = [new PurchaseProduct { Quantity = listing.Quantity, PricePerUnit = listing.Price }]
        });
    }

    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/listings/recent")]
    [Route("api/v2/characters/{characterId}/market/listings/recent")]
    public ActionResult GetRecentListings(string characterId)
    {
        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        return Ok(_db.Listings.Where(l => l.CharacterGuid == charGuid && l.Status != "active")
            .OrderByDescending(l => l.CreatedAt).Take(20).ToList().Select(ListingRow).ToArray());
    }

    // ─── Buy Orders ──────────────────────────────────────────────────────────
    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/buy_orders")]
    [Route("api/v2/characters/{characterId}/market/buy_orders")]
    public ActionResult GetBuyOrders(string characterId)
    {
        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        return Ok(BuyOrders.Values.Where(o => o.CharacterGuid == charGuid && o.Status == "active")
            .OrderByDescending(o => o.CreatedAt).Select(OrderRow).ToArray());
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/buy_orders")]
    [Route("api/v2/characters/{characterId}/market/buy_orders")]
    public ActionResult CreateBuyOrder(string characterId, [FromBody] CreateBuyOrderRequest req)
    {
        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        var price = req.PricePerUnit != 0 ? req.PricePerUnit : req.Price;
        var quantity = req.Quantity != 0 ? req.Quantity : 1;
        if (charGuid == 0 || req.ItemSdbId == 0 || price == 0)
        {
            return BadRequest(new { message = "Invalid buy order." });
        }

        // The crystite is held while the order is open and given back on cancel.
        if (!new MarketLedger(_chars).AdjustCrystite(charGuid, -(long)price * quantity, out var error))
        {
            return BadRequest(new { message = error });
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var id = System.Threading.Interlocked.Increment(ref _nextOrderId);
        var order = new BuyOrder
        {
            Id = id,
            CharacterGuid = charGuid,
            ItemSdbId = req.ItemSdbId,
            Price = price,
            Quantity = quantity,
            CreatedAt = now,
            Status = "active"
        };

        BuyOrders[id] = order;
        SaveBuyOrders();
        return Ok(new { success = true, buy_order = order, quantity, total_price = (long)price * quantity });
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/buy_orders/{orderId}/cancel")]
    [Route("api/v2/characters/{characterId}/market/buy_orders/{orderId}/cancel")]
    public ActionResult CancelBuyOrder(string characterId, string orderId)
    {
        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        if (!ulong.TryParse(orderId, out var id) || !BuyOrders.TryGetValue(id, out var order) || order.CharacterGuid != charGuid)
        {
            return NotFound(new { message = "Buy order not found" });
        }

        lock (PurchaseLock)
        {
            if (order.Status != "active")
            {
                return BadRequest(new { message = "Buy order not active" });
            }

            order.Status = "cancelled";
            new MarketLedger(_chars).AdjustCrystite(order.CharacterGuid, (long)order.Price * order.Quantity, out _);
            SaveBuyOrders();
        }

        return Ok(new { success = true });
    }

    /// <summary>QA 2026-10-08: the game server forwards GSS FillBuyOrder here (local callers only): the seller sells
    /// up to `quantity` to the best open buy orders paying at least `price_per_unit`. The goods leave the seller through
    /// the game server, the held crystite goes to the seller and the goods to each buyer.</summary>
    [HttpPost]
    [Route("api/internal/market/buy_orders/fill")]
    public ActionResult InternalFillBuyOrders([FromBody] InternalFillRequest req)
    {
        if (!MarketLedger.IsLocal(HttpContext))
        {
            return Forbid();
        }

        var seller = req.CharacterGuid & ~0xFFUL;
        lock (PurchaseLock)
        {
            var orders = BuyOrders.Values
                .Where(o => o.Status == "active" && o.ItemSdbId == req.ItemSdbId && o.Price >= req.PricePerUnit && o.Quantity > 0 && o.CharacterGuid != seller)
                .OrderByDescending(o => o.Price).ThenBy(o => o.CreatedAt).ToList();
            uint left = Math.Max(1, req.Quantity);
            var plan = new List<(BuyOrder Order, uint Take)>();
            foreach (var o in orders)
            {
                if (left == 0)
                {
                    break;
                }

                uint take = Math.Min(left, o.Quantity);
                plan.Add((o, take));
                left -= take;
            }

            uint qty = (uint)plan.Sum(x => x.Take);
            if (qty == 0)
            {
                return NotFound(new { message = "No buy order at that price." });
            }

            var ledger = new MarketLedger(_chars);
            if (!ledger.Consume(seller, req.ItemSdbId, qty, out var error))
            {
                return BadRequest(new { message = error });
            }

            long total = 0;
            foreach (var (order, take) in plan)
            {
                order.Quantity -= take;
                if (order.Quantity == 0)
                {
                    order.Status = "filled";
                }

                total += (long)order.Price * take;
                ledger.Grant(order.CharacterGuid, order.ItemSdbId, take);
            }

            ledger.AdjustCrystite(seller, total - SellingFee(total), out _);
            SaveBuyOrders();
            _logger.LogInformation("Market fill: char {Char} sold {Qty}x {Sdb} for {Total}", seller, qty, req.ItemSdbId, total);
            return Ok(new { success = true, quantity = qty, total_price = total });
        }
    }

    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/buy_orders/recent")]
    [Route("api/v2/characters/{characterId}/market/buy_orders/recent")]
    public ActionResult GetRecentBuyOrders(string characterId)
    {
        var charGuid = MarketLedger.ParseCharacter(characterId, _chars);
        return Ok(BuyOrders.Values.Where(o => o.CharacterGuid == charGuid && o.Status != "active")
            .OrderByDescending(o => o.CreatedAt).Take(20).Select(OrderRow).ToArray());
    }

    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/purchases")]
    [Route("api/v2/characters/{characterId}/market/purchases")]
    public ActionResult GetPurchases(string characterId)
    {
        return Ok(new { purchases = Array.Empty<object>() });
    }

    private void LoadMarketData()
    {
        try
        {
            var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = new SnakeCasePropertyNamingPolicy() };
            if (System.IO.File.Exists("Data/ItemDisplayAttributes.json"))
            {
                var attributes = System.IO.File.ReadAllText("Data/ItemDisplayAttributes.json");
                _itemDisplayAttributes = JsonSerializer.Deserialize<Dictionary<string, ItemDisplayAttribute>>(attributes, jsonOptions);
            }

            if (System.IO.File.Exists("Data/MarketCategories.json"))
            {
                var categories = System.IO.File.ReadAllText("Data/MarketCategories.json");
                _marketCategories = JsonSerializer.Deserialize<List<MarketCategory>>(categories, jsonOptions);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load market static data");
        }
    }
}

public class MarketListing
{
    public ulong Id { get; set; }
    public ulong CharacterGuid { get; set; }
    public uint ItemSdbId { get; set; }
    public string ItemToken { get; set; } = string.Empty;
    public uint Price { get; set; }
    public uint Quantity { get; set; }
    public uint Fee { get; set; }
    public long CreatedAt { get; set; }
    public long ExpiresAt { get; set; }
    public string Status { get; set; } = "active";
}

public class BuyOrder
{
    public ulong Id { get; set; }
    public ulong CharacterGuid { get; set; }
    public uint ItemSdbId { get; set; }
    public uint Price { get; set; }
    public uint Quantity { get; set; }
    public long CreatedAt { get; set; }
    public string Status { get; set; } = "active";
}

public class MarketSearchRequest
{
    public uint[]? ItemSdbIds { get; set; }
    public int Page { get; set; } = 1;
}

public class InternalListingRequest
{
    public ulong CharacterGuid { get; set; }
    public uint ItemSdbId { get; set; }
    public ulong ItemGuid { get; set; }
    public uint Quantity { get; set; }
    public uint PricePerUnit { get; set; }
}

public class InternalFillRequest
{
    public ulong CharacterGuid { get; set; }
    public uint ItemSdbId { get; set; }
    public uint PricePerUnit { get; set; }
    public uint Quantity { get; set; }
}

public class PurchaseRequest
{
    public uint ItemSdbId { get; set; }
    public string? ItemToken { get; set; }
    public PurchaseProduct[]? Products { get; set; }
}

public class PurchaseProduct
{
    public uint Quantity { get; set; }
    public uint PricePerUnit { get; set; }
}

public class CreateListingRequest
{
    public uint PricePerUnit { get; set; }
    public uint ItemSdbId { get; set; }
    public string? ItemToken { get; set; }
    public uint Price { get; set; }
    public uint Quantity { get; set; } = 1;
}

public class CreateBuyOrderRequest
{
    public uint PricePerUnit { get; set; }
    public uint ItemSdbId { get; set; }
    public uint Price { get; set; }
    public uint Quantity { get; set; } = 1;
}
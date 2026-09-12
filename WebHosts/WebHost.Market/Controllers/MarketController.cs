#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Shared.Common;
using Shared.Web;
using WebHost.Market.Models;

namespace WebHost.Market.Controllers;

[ApiController]
public class MarketController : ControllerBase
{
    private static readonly ConcurrentDictionary<ulong, MarketListing> Listings = new();
    private static readonly ConcurrentDictionary<ulong, BuyOrder> BuyOrders = new();
    private static ulong _nextListingId = 500000;
    private static ulong _nextOrderId = 600000;

    private readonly ILogger<MarketController> _logger;
    private Dictionary<string, ItemDisplayAttribute>? _itemDisplayAttributes;
    private List<MarketCategory>? _marketCategories;

    static MarketController()
    {
        ulong id1 = _nextListingId++;
        Listings[id1] = new MarketListing
        {
            Id = id1,
            CharacterGuid = 9168405683928077054,
            ItemSdbId = 10,
            ItemToken = "10",
            Price = 1,
            Quantity = 5000,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (30 * 86400),
            Status = "active"
        };

        ulong id2 = _nextListingId++;
        Listings[id2] = new MarketListing
        {
            Id = id2,
            CharacterGuid = 9168405683928077054,
            ItemSdbId = 76331,
            ItemToken = "76331",
            Price = 250,
            Quantity = 5,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (30 * 86400),
            Status = "active"
        };
    }

    public MarketController(ILogger<MarketController> logger)
    {
        _logger = logger;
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
        var ids = req.ItemSdbIds ?? [];
        var results = new List<object>();

        foreach (var sdbId in ids)
        {
            var active = Listings.Values
                .Where(l => l.ItemSdbId == sdbId && l.Status == "active")
                .ToList();

            var lowest = active.Count > 0 ? active.Min(l => l.Price) : 50;
            var count = active.Sum(l => l.Quantity);

            results.Add(new
            {
                item_sdb_id = sdbId,
                lowest_price = lowest,
                quantity_available = Math.Max(count, 5),
                recent_sales_avg = lowest
            });
        }

        return Ok(new
        {
            page = req.Page > 0 ? req.Page : 1,
            results = results.ToArray()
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

        var activeListings = Listings.Values
            .Where(l => (l.ItemToken == token || l.ItemSdbId == sdbId) && l.Status == "active")
            .OrderBy(l => l.Price)
            .Take(20)
            .ToList();

        var activeOrders = BuyOrders.Values
            .Where(o => o.ItemSdbId == sdbId && o.Status == "active")
            .OrderByDescending(o => o.Price)
            .Take(20)
            .ToList();

        return Ok(new
        {
            token = token,
            item_sdb_id = sdbId,
            sell_orders = activeListings.Select(l => new { id = l.Id, price = l.Price, quantity = l.Quantity, expires_at = l.ExpiresAt }),
            buy_orders = activeOrders.Select(o => new { id = o.Id, price = o.Price, quantity = o.Quantity, created_at = o.CreatedAt }),
            lowest_price = activeListings.Count > 0 ? activeListings.Min(l => l.Price) : 50,
            highest_bid = activeOrders.Count > 0 ? activeOrders.Max(o => o.Price) : 25
        });
    }

    // ─── Character Listings ───────────────────────────────────────────────────
    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/listings")]
    [Route("api/v2/characters/{characterId}/market/listings")]
    public ActionResult GetCharacterListings(string characterId)
    {
        ulong.TryParse(characterId, out var charGuid);

        var playerListings = Listings.Values
            .Where(l => l.CharacterGuid == charGuid && l.Status == "active")
            .OrderByDescending(l => l.CreatedAt)
            .ToList();

        return Ok(new
        {
            max_listings = 20,
            listings = playerListings
        });
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/listings")]
    [Route("api/v2/characters/{characterId}/market/listings")]
    public ActionResult CreateListing(string characterId, [FromBody] CreateListingRequest req)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            charGuid = 1001;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var id = _nextListingId++;

        var listing = new MarketListing
        {
            Id = id,
            CharacterGuid = charGuid,
            ItemSdbId = req.ItemSdbId,
            ItemToken = req.ItemToken ?? req.ItemSdbId.ToString(),
            Price = req.Price,
            Quantity = req.Quantity != 0 ? req.Quantity : 1,
            Fee = (uint)(req.Price * 0.1),
            CreatedAt = now,
            ExpiresAt = now + (30 * 86400),
            Status = "active"
        };

        Listings[id] = listing;
        return Ok(new { success = true, listing });
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/listings/{listingId}/cancel")]
    [Route("api/v2/characters/{characterId}/market/listings/{listingId}/cancel")]
    public ActionResult CancelListing(string characterId, string listingId)
    {
        if (!ulong.TryParse(listingId, out var id) || !Listings.TryGetValue(id, out var listing))
        {
            return NotFound(new { error = "Listing not found" });
        }

        listing.Status = "cancelled";
        return Ok(new { success = true });
    }

    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/listings/recent")]
    [Route("api/v2/characters/{characterId}/market/listings/recent")]
    public ActionResult GetRecentListings(string characterId)
    {
        ulong.TryParse(characterId, out var charGuid);

        var recent = Listings.Values
            .Where(l => l.CharacterGuid == charGuid && l.Status != "active")
            .Take(20)
            .ToList();

        return Ok(new { listings = recent });
    }

    // ─── Buy Orders ──────────────────────────────────────────────────────────
    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/buy_orders")]
    [Route("api/v2/characters/{characterId}/market/buy_orders")]
    public ActionResult GetBuyOrders(string characterId)
    {
        ulong.TryParse(characterId, out var charGuid);

        var orders = BuyOrders.Values
            .Where(o => o.CharacterGuid == charGuid && o.Status == "active")
            .ToList();

        return Ok(new { buy_orders = orders });
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/buy_orders")]
    [Route("api/v2/characters/{characterId}/market/buy_orders")]
    public ActionResult CreateBuyOrder(string characterId, [FromBody] CreateBuyOrderRequest req)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            charGuid = 1001;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var id = _nextOrderId++;

        var order = new BuyOrder
        {
            Id = id,
            CharacterGuid = charGuid,
            ItemSdbId = req.ItemSdbId,
            Price = req.Price,
            Quantity = req.Quantity != 0 ? req.Quantity : 1,
            CreatedAt = now,
            Status = "active"
        };

        BuyOrders[id] = order;
        return Ok(new { success = true, buy_order = order });
    }

    [HttpPost]
    [Route("api/v1/characters/{characterId}/market/buy_orders/{orderId}/cancel")]
    [Route("api/v2/characters/{characterId}/market/buy_orders/{orderId}/cancel")]
    public ActionResult CancelBuyOrder(string characterId, string orderId)
    {
        if (!ulong.TryParse(orderId, out var id) || !BuyOrders.TryGetValue(id, out var order))
        {
            return NotFound(new { error = "Buy order not found" });
        }

        order.Status = "cancelled";
        return Ok(new { success = true });
    }

    [HttpGet]
    [Route("api/v1/characters/{characterId}/market/buy_orders/recent")]
    [Route("api/v2/characters/{characterId}/market/buy_orders/recent")]
    public ActionResult GetRecentBuyOrders(string characterId)
    {
        ulong.TryParse(characterId, out var charGuid);

        var recent = BuyOrders.Values
            .Where(o => o.CharacterGuid == charGuid && o.Status != "active")
            .Take(20)
            .ToList();

        return Ok(new { buy_orders = recent });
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

public class CreateListingRequest
{
    public uint ItemSdbId { get; set; }
    public string? ItemToken { get; set; }
    public uint Price { get; set; }
    public uint Quantity { get; set; } = 1;
}

public class CreateBuyOrderRequest
{
    public uint ItemSdbId { get; set; }
    public uint Price { get; set; }
    public uint Quantity { get; set; } = 1;
}
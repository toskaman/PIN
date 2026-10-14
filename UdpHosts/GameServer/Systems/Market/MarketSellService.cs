#nullable enable
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using AeroMessages.GSS.Character.Event;
using Serilog;

namespace GameServer.Systems.Market;

/// <summary>QA 2026-10-08/09: server side of Market.SellItem / SellResourceStack (GSS ListItemForSale) and
/// Market.FillBuyOrder. The game server owns the live inventory, so it removes the goods (and the 5% listing fee the
/// client shows) itself, records the listing in WebHost.Market through its local-only route, gives everything back if
/// the market refuses, and answers the client with MarketRequestComplete (Market.lua OnMarketListingComplete).</summary>
public static class MarketSellService
{
    public const uint CrystiteSdbId = 10;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static string MarketUrl => Environment.GetEnvironmentVariable("PIN_MARKET_URL") ?? "http://127.0.0.1:4410";

    /// <summary>Listing fee shown by the client's sell page: 5% of the asking total, at least 1.</summary>
    public static long ListingFee(long total) => Math.Max(1, total * 5 / 100);

    public static void List(INetworkPlayer player, ulong requestId, ulong itemGuid, uint sdbId, int quantity, ulong pricePerUnit, ILogger? logger)
    {
        var inv = player.Inventory;
        if (inv == null || player.CharacterEntity == null)
        {
            return;
        }

        uint qty = (uint)Math.Max(1, quantity);
        if (itemGuid != 0)
        {
            if (!inv.TryGetItem(itemGuid, out var item))
            {
                Complete(player, MarketRequestComplete.MarketRequestType.ListItemForSale, requestId, "ERR_ITEM_NOT_FOUND", "Item not found.", null);
                return;
            }

            sdbId = item.SdbId;
            qty = 1;
            MarketEscrow.Put(itemGuid, item.SdbId, item.Durability, item.Modules);
        }

        if (sdbId == 0 || pricePerUnit == 0 || pricePerUnit > uint.MaxValue)
        {
            Complete(player, MarketRequestComplete.MarketRequestType.ListItemForSale, requestId, "ERR_INVALID_PRICE", "Invalid price.", null);
            return;
        }

        long fee = ListingFee((long)pricePerUnit * qty);
        long crystite = inv.GetResourceQuantity(CrystiteSdbId);
        long needCrystite = fee + (sdbId == CrystiteSdbId ? qty : 0);
        if (crystite < needCrystite)
        {
            Complete(player, MarketRequestComplete.MarketRequestType.ListItemForSale, requestId, "ERR_INSUFFICIENT_QUANTITY", "Not enough crystite for the listing fee.", null);
            return;
        }

        bool removed = itemGuid != 0 ? inv.RemoveItem(itemGuid) : inv.ConsumeItemOrResource(sdbId, qty);
        if (!removed)
        {
            Complete(player, MarketRequestComplete.MarketRequestType.ListItemForSale, requestId, "ERR_INSUFFICIENT_QUANTITY", "Not enough items.", null);
            return;
        }

        inv.ConsumeResource(CrystiteSdbId, (uint)fee);
        Persistence.InventoryAutosave.SaveNow(player);
        ulong charId = player.CharacterId & ~0xFFUL;
        var body = new { character_guid = charId, item_sdb_id = sdbId, item_guid = itemGuid, quantity = qty, price_per_unit = (uint)pricePerUnit };
        _ = Task.Run(async () =>
        {
            string code = "ERR_MARKET_UNAVAILABLE", message = "The market is unavailable.";
            string? listingId = null;
            try
            {
                var resp = await Http.PostAsJsonAsync($"{MarketUrl}/api/internal/market/listings", body);
                var text = await resp.Content.ReadAsStringAsync();
                (code, message, listingId) = Parse(text, resp.IsSuccessStatusCode);
            }
            catch (Exception ex)
            {
                logger?.Warning(ex, "Market host unreachable");
            }

            if (listingId == null)
            {
                // give everything back
                if (itemGuid != 0)
                {
                    var kept = MarketEscrow.Take(itemGuid);
                    inv.RegisterItem(itemGuid, sdbId, kept?.Durability ?? 1000, kept?.Modules);
                }
                else
                {
                    inv.AddItemOrResource(sdbId, qty);
                }

                inv.AddResource(CrystiteSdbId, (uint)fee);
                Persistence.InventoryAutosave.SaveNow(player);
                logger?.Warning("Market listing refused for {Char}: {Code} {Message}", charId, code, message);
            }
            else
            {
                logger?.Information("Market listing {Listing}: char {Char} {Qty}x {Sdb} @ {Price} (fee {Fee})", listingId, charId, qty, sdbId, pricePerUnit, fee);
            }

            Complete(player, MarketRequestComplete.MarketRequestType.ListItemForSale, requestId, listingId == null ? code : null, message, listingId);
        });
    }

    /// <summary>Market.FillBuyOrder(sdbId, itemGuid, quantity, pricePerUnit): sells to the best buy orders at that price.</summary>
    public static void FillOrder(INetworkPlayer player, ulong requestId, uint sdbId, int quantity, ulong pricePerUnit, ILogger? logger)
    {
        ulong charId = player.CharacterId & ~0xFFUL;
        _ = Task.Run(async () =>
        {
            string? code = "ERR_MARKET_UNAVAILABLE";
            string message = "The market is unavailable.";
            try
            {
                var resp = await Http.PostAsJsonAsync($"{MarketUrl}/api/internal/market/buy_orders/fill",
                    new { character_guid = charId, item_sdb_id = sdbId, quantity = (uint)Math.Max(1, quantity), price_per_unit = (uint)Math.Min(pricePerUnit, uint.MaxValue) });
                var text = await resp.Content.ReadAsStringAsync();
                (code, message, _) = Parse(text, resp.IsSuccessStatusCode);
                code = resp.IsSuccessStatusCode ? null : code;
                logger?.Information("Market fill {Qty}x {Sdb} @ {Price} by {Char}: {Status} {Body}", quantity, sdbId, pricePerUnit, charId, resp.StatusCode, text);
            }
            catch (Exception ex)
            {
                logger?.Warning(ex, "Market host unreachable (fill order)");
            }

            Complete(player, MarketRequestComplete.MarketRequestType.FillBuyOrder, requestId, code, message, null);
        });
    }

    private static (string Code, string Message, string? ListingId) Parse(string text, bool ok)
    {
        string code = ok ? string.Empty : "ERR_MARKET_REFUSED", message = string.Empty;
        string? listingId = null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
            {
                code = c.GetString() ?? code;
            }

            if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
            {
                message = m.GetString() ?? message;
            }

            if (ok && root.TryGetProperty("listing_id", out var l))
            {
                listingId = l.ToString();
            }
        }
        catch (JsonException)
        {
        }

        return (code, message, listingId);
    }

    private static void Complete(INetworkPlayer player, MarketRequestComplete.MarketRequestType type, ulong reference, string? code, string message, string? listingId)
    {
        if (player.CharacterEntity == null)
        {
            return;
        }

        player.NetChannels[ChannelType.ReliableGss].SendMessage(new MarketRequestComplete
        {
            Type = type,
            Reference = reference,
            Failed = (byte)(code == null ? 0 : 1),
            Code = code ?? string.Empty,
            Message = message ?? string.Empty,
            ListingId = listingId ?? string.Empty,
        }, player.CharacterEntity.EntityId);
    }
}

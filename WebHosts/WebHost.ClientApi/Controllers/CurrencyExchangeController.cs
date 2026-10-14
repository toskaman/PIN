#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Data;

namespace WebHost.ClientApi.Controllers;

[ApiController]
public class CurrencyExchangeController : ControllerBase
{
    private readonly ExchangeDbContext _db;
    private readonly ICharactersRepository _chars;

    private readonly Services.RbExchangeBook _book;

    // Round 6 smoke fix: two public constructors made ASP.NET DI fail (HTTP 500 on every exchange route).
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public CurrencyExchangeController(ExchangeDbContext db, ICharactersRepository chars)
        : this(db, chars, new Services.RbExchangeBook(new Services.CurrencyLedger(chars)))
    {
    }

    public CurrencyExchangeController(ExchangeDbContext db, ICharactersRepository chars, Services.RbExchangeBook book)
    {
        _db = db;
        _chars = chars;
        _book = book;
    }

    [Route("api/v2/rb_exchanges/rates")]
    [HttpGet]
    [Produces("application/json")]
    public object GetRates() => _book.Rates();

    [Route("api/v2/characters/{characterId}/rb_exchanges")]
    [HttpGet]
    [Produces("application/json")]
    public object GetCharacterListings(string characterId)
    {
        // Release gate 2026-09-28: escrowed order book (Services.RbExchangeBook). Pre-containment rows in the old
        // exchange.sqlite were never escrowed and are not shown or refundable.
        return ulong.TryParse(characterId, out var guid) ? _book.ActiveFor(guid) : Array.Empty<Services.RbOrder>();
    }

    [Route("api/v2/characters/{characterId}/rb_exchanges/recent")]
    [HttpGet]
    [Produces("application/json")]
    public object GetCharacterRecent(string characterId)
    {
        return ulong.TryParse(characterId, out var guid) ? _book.HistoryFor(guid) : Array.Empty<Services.RbOrder>();
    }

    [Route("api/v2/characters/{characterId}/rb_exchanges")]
    [HttpPost]
    [Produces("application/json")]
    public object PostListing(string characterId, [FromBody] RbExchangePostReq req)
    {
        if (!ulong.TryParse(characterId, out var guid) || req == null)
        {
            return BadRequest(new { code = "CURRENCY_EXCHANGE_BAD_REQUEST", message = "Malformed listing." });
        }

        var result = _book.Post(guid, req.Operation, req.Rb, req.PricePerUnit);
        return result.Success ? Ok(result.Order) : ToError(result);
    }

    [Route("api/v2/characters/{characterId}/rb_exchanges/{listingId}/cancel")]
    [HttpPost]
    [Produces("application/json")]
    public object CancelListing(string characterId, string listingId)
    {
        // Only escrowed orders of the new book can be cancelled; old exchange.sqlite rows are not refundable.
        if (!ulong.TryParse(characterId, out var guid) || !long.TryParse(listingId, out var id))
        {
            return BadRequest(new { code = "CURRENCY_EXCHANGE_UNKNOWN_LISTING", message = "Unknown listing." });
        }

        var result = _book.Cancel(guid, id);
        return result.Success ? Ok(result.Order) : ToError(result);
    }

    private ObjectResult ToError(Services.RbExchangeResult result)
    {
        int status = result.Code switch
        {
            "ERR_GAME_SERVER_TIMEOUT" or "ERR_GAME_SERVER_UNAVAILABLE" => 503,
            "CURRENCY_EXCHANGE_UNKNOWN_LISTING" => 404,
            _ => 400,
        };
        return StatusCode(status, new { code = result.Code, message = result.Message });
    }

    [Route("api/v3/characters/{characterId}/currency_exchange")]
    [HttpGet]
    [Produces("application/json")]
    public object CurrencyExchange(string characterId)
    {
        // Round 6: CurrencyExchange.lua reads an array and needs the Crystite (10) -> Credits (30101) row. The client's
        // own example ({quantity:1000} -> {quantity:10, remaining:990}) gives 100 Crystite per Credit and a daily
        // allowance of 1000 conversion units, reset at 00:00 UTC. "remaining" is read from the shared economy ledger.
        uint remaining = Shared.Common.Economy.StoreCatalog.DailyCreditLimit;
        var dir = Services.TransactionBridgeClient.ServerDataDirectory;
        if (dir != null && ulong.TryParse(characterId, out var guid))
        {
            remaining = Shared.Common.Economy.EconomyLedger.RemainingCredits(Shared.Common.Economy.EconomyLedger.Get(guid, dir), DateTime.UtcNow);
        }

        return new[]
        {
            new
            {
                from_sdb_id = Shared.Common.Economy.StoreCatalog.CrystiteSdbId,
                to_sdb_id = Shared.Common.Economy.StoreCatalog.CreditsSdbId,
                from_quantity = Shared.Common.Economy.StoreCatalog.CrystitePerCredit,
                to_quantity = 1u,
                daily_limit = Shared.Common.Economy.StoreCatalog.DailyCreditLimit,
                remaining,
                active = true,
            },
        };
    }

    [Route("api/v3/characters/{characterId}/currency_exchange")]
    [HttpPost]
    [Produces("application/json")]
    public object PostCurrencyExchange(string characterId, [FromBody] CurrencyExchangePostReq? req)
    {
        if (!ulong.TryParse(characterId, out var guid) || req == null)
        {
            return BadRequest(new { code = "ERR_EXCHANGE_INVALID", message = "Malformed exchange request." });
        }

        var reply = Services.TransactionBridgeClient.ConvertCurrency(guid, req.FromSdbId, req.ToSdbId, req.Quantity);
        if (!reply.Success)
        {
            int status = reply.Code switch
            {
                "ERR_GAME_SERVER_TIMEOUT" or "ERR_GAME_SERVER_UNAVAILABLE" => 503,
                "ERR_NOT_CONNECTED" => 409,
                _ => 400,
            };
            return StatusCode(status, new { code = reply.Code, message = reply.Message });
        }

        var values = reply.Values ?? new Dictionary<string, long>();
        return Ok(new
        {
            item_sdb_id = values.GetValueOrDefault("item_sdb_id", Shared.Common.Economy.StoreCatalog.CreditsSdbId),
            quantity = values.GetValueOrDefault("quantity"),
            remaining = values.GetValueOrDefault("remaining"),
        });
    }
}

public class CurrencyExchangePostReq
{
    [System.Text.Json.Serialization.JsonPropertyName("from_sdb_id")]
    public uint FromSdbId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("to_sdb_id")]
    public uint ToSdbId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("quantity")]
    public long Quantity { get; set; }
}

public class RbExchangePostReq
{
    [System.Text.Json.Serialization.JsonPropertyName("operation")]
    public string? Operation { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("rb")]
    public long Rb { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("price_per_unit")]
    public long PricePerUnit { get; set; }
}

public class ExchangeListing
{
    public long Id { get; set; }
    public string CharacterId { get; set; } = string.Empty;
    public string Operation { get; set; } = "sell";
    public int Rb { get; set; }
    public int PricePerUnit { get; set; }
    public long CreatedAt { get; set; }
    public long? CancelledAt { get; set; }
    public string Status { get; set; } = "active";
}

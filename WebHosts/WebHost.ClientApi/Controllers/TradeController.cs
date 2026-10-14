#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;

namespace WebHost.ClientApi.Controllers;

[ApiController]
public class TradeController : ControllerBase
{
    public static readonly uint[] AllHeads =
    [
        10002, 10003, 10004, 10005, 10006, 10007, 10008, 10010, 10011, 10012, 10013, 10014, 10016, 10017,
        10018, 10019, 10020, 10026, 10027, 10028, 10029, 10030, 10031, 10032, 10033, 10034, 10035, 10036,
        10037, 10038, 10039, 10040, 10140, 10141, 10142, 10143, 10144, 10145, 10146, 10147, 10148, 10149,
        10150, 10151, 10152, 10153, 10154, 10155, 10156, 10157, 10158, 10159, 10160, 10161, 10162, 10163,
        10164, 10165, 10166, 10167, 10168, 10169, 10170, 10171, 10172, 10173, 10174
    ];

    public static readonly uint[] AllHeadAccessories =
    [
        10002, 10003, 10010, 10013, 10014, 10017, 10018, 10019, 10021, 10022, 10043, 10044, 10045, 10046,
        10086, 10087, 10088, 10089, 10090, 10091, 10092, 10093, 10094, 10095, 10096, 10097, 10098, 10100,
        10101, 10102, 10103, 10104, 10105, 10106, 10107, 10108, 10110, 10111, 10112, 10113, 10114, 10115,
        10116, 10117, 10119, 10120, 10121, 10122, 10123, 10125, 10126, 10127, 10229, 10230, 10231, 10233,
        10234, 10235, 10236, 10237, 10238, 10239, 10240, 10241, 10242, 10243, 10244, 10245, 10246, 10247,
        10248, 10249
    ];

    [Route("api/v3/trade/products/garage_slot_perk_respec")]
    [HttpGet]
    [Produces("application/json")]
    public object GarageSlotPerkRespec()
    {
        // Round 6: PerkSelection.lua reads args[1] / iterates products {id, remote_id, quantity, prices[{id, amount, currency_type}]}.
        return new[] { ToWire(Shared.Common.Economy.StoreCatalog.PerkRespec()) };
    }

    [Route("api/v3/trade/products/inventory_expansion")]
    [HttpGet]
    [Produces("application/json")]
    public object InventoryExpansion()
    {
        // Round 6: Inventory.lua sorts this array by price and buys g_Unlocks[1 + owned expansions].
        return Shared.Common.Economy.StoreCatalog.InventoryExpansions().Select(ToWire).ToArray();
    }

    [NonAction]
    public static object ToWire(Shared.Common.Economy.StoreProduct p) => new
    {
        id = p.Id,
        remote_id = p.RemoteId,
        remote_type = p.Kind,
        quantity = p.Quantity,
        prices = new[] { new { id = p.PriceId, amount = p.Amount, currency_type = p.Currency } },
    };

    [Route("api/v3/trade/products")]
    [HttpGet]
    [HttpPost]
    [Produces("application/json")]
    public async System.Threading.Tasks.Task<IActionResult> TradeProducts()
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Query parameters (e.g. ?types[]=head or ?types=head)
        foreach (var key in Request.Query.Keys)
        {
            if (key.Equals("types", StringComparison.OrdinalIgnoreCase) || key.StartsWith("types[", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var val in Request.Query[key])
                {
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        types.Add(val.Trim());
                    }
                }
            }
        }

        // 2. Form data
        if (Request.HasFormContentType)
        {
            try
            {
                var form = await Request.ReadFormAsync();
                foreach (var key in form.Keys)
                {
                    if (key.Equals("types", StringComparison.OrdinalIgnoreCase) || key.StartsWith("types[", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var val in form[key])
                        {
                            if (!string.IsNullOrWhiteSpace(val))
                            {
                                types.Add(val.Trim());
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore parse errors and fallback
            }
        }
        else if (Request.ContentLength > 0 && Request.Body != null)
        {
            // 3. JSON body
            try
            {
                using var reader = new System.IO.StreamReader(Request.Body, System.Text.Encoding.UTF8, true, 1024, leaveOpen: true);
                var bodyText = await reader.ReadToEndAsync();
                if (!string.IsNullOrWhiteSpace(bodyText))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(bodyText);
                    if (doc.RootElement.TryGetProperty("types", out var typesProp) && typesProp.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var el in typesProp.EnumerateArray())
                        {
                            var str = el.GetString();
                            if (!string.IsNullOrWhiteSpace(str))
                            {
                                types.Add(str.Trim());
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore parse errors and fallback
            }
        }

        var products = GetProductsForTypes(types);
        return Ok(products);
    }

    [NonAction]
    public List<VisualProduct> TradeProducts(TradeProductsRequest? request)
    {
        var types = new HashSet<string>(request?.Types ?? [], StringComparer.OrdinalIgnoreCase);
        return GetProductsForTypes(types);
    }

    // Round 6: Squad Builder board (SquadBuilderAPI.lua). GET params: show_mine, level, page, per_page, query;
    // response {results, total_count}; POST body = the post, response = the stored post (client reads resp.id).
    [Route("api/v3/squad_builder/{list:regex(^(lfp|lfs)$)}")]
    [HttpGet]
    [Produces("application/json")]
    public object SquadBuilderList(string list, [FromQuery] int? level, [FromQuery] string? query, [FromQuery] int page = 1, [FromQuery(Name = "per_page")] int perPage = 10)
    {
        var (results, total) = Services.SquadBuilderBoard.Shared.Query(list, level, query, page, perPage);
        return new { results, total_count = total };
    }

    [Route("api/v3/squad_builder/{list:regex(^(lfp|lfs)$)}")]
    [HttpPost]
    [Produces("application/json")]
    public object SquadBuilderPost(string list, [FromBody] Services.SquadBuilderPost? post)
    {
        if (post == null || string.IsNullOrWhiteSpace(post.Name) && string.IsNullOrWhiteSpace(post.Title))
        {
            return BadRequest(new { code = "SB_INVALID_POST", message = "A post needs a name or a title." });
        }

        return Ok(Services.SquadBuilderBoard.Shared.Post(list, post));
    }

    [Route("api/v3/squad_builder/{list:regex(^(lfp|lfs)$)}/{id}")]
    [HttpDelete]
    [Produces("application/json")]
    public object SquadBuilderDelete(string list, long id)
    {
        return new { success = Services.SquadBuilderBoard.Shared.Remove(list, id) };
    }

    [Route("api/v3/trade/products/item/{itemId}")]
    [HttpGet]
    [Produces("application/json")]
    public object GetTradeProductByItem(uint itemId)
    {
        // Round 6: ChatInput.lua buys SIN chat items with product.prices[1] (currency_type .. "s" for the wallet).
        var product = Shared.Common.Economy.StoreCatalog.ItemProduct(itemId);
        return product == null ? Array.Empty<object>() : new[] { ToWire(product) };
    }

    private List<VisualProduct> GetProductsForTypes(HashSet<string> types)
    {
        bool all = types.Count == 0;
        var products = new List<VisualProduct>();

        if (all || types.Contains("head"))
        {
            foreach (var id in AllHeads)
            {
                products.Add(new VisualProduct { RemoteType = "head", RemoteId = id });
            }
        }

        if (all || types.Contains("head_accessory"))
        {
            foreach (var id in AllHeadAccessories)
            {
                products.Add(new VisualProduct { RemoteType = "head_accessory", RemoteId = id });
            }
        }

        if (all || types.Contains("decals"))
        {
            products.Add(new VisualProduct { RemoteType = "decals", RemoteId = 10000 });
            products.Add(new VisualProduct { RemoteType = "decals", RemoteId = 10020 });
        }

        if (all || types.Contains("ornaments"))
        {
            products.Add(new VisualProduct { RemoteType = "ornaments", RemoteId = 10000 });
            products.Add(new VisualProduct { RemoteType = "ornaments", RemoteId = 10001 });
        }

        return products;
    }
}

public class TradeProductsRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("types")]
    public System.Collections.Generic.List<string> Types { get; set; } = [];
}

public class VisualProduct
{
    [System.Text.Json.Serialization.JsonPropertyName("remote_type")]
    public string RemoteType { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("remote_id")]
    public uint RemoteId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("prices")]
    public System.Collections.Generic.List<ProductPrice> Prices { get; set; } = [new ProductPrice { Amount = 0, CurrencyType = "redbeans" }];
}

public class ProductPrice
{
    [System.Text.Json.Serialization.JsonPropertyName("amount")]
    public int Amount { get; set; } = 0;

    [System.Text.Json.Serialization.JsonPropertyName("currency_type")]
    public string CurrencyType { get; set; } = "redbeans";
}
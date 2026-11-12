#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using StoreCatalog = Shared.Common.Economy.StoreCatalog;
using WebHost.ClientApi.Services;
using WebHost.Store.Models;

namespace WebHost.Store.Controllers;

/// <summary>
/// QA 2026-10-09: the Red Bean Store (store_host, 4406). The client loads it in its web frame
/// (Mainframe.lua: "U" key, the Dashboard ad, the vendor shortcut) and reads products.json for the Dashboard ad.
/// The previous page sold invented products (wrong SDB ids: the "glider" was a frame module, the "VIP" did not exist),
/// showed a hard-coded wallet and offered a free "reward chest". It now sells what prod-1962 really sold for Red Beans
/// (Shared.Common.Economy.StoreCatalog: the ten advanced battleframes and the inventory expansions), charges through the
/// game server (which owns the live wallet) and uses the game's own art (BattleframeBGs.dds, icons_currency_new.dds)
/// and fonts (EurostileLTStd from the client install when present).
/// </summary>
[ApiController]
public class StoreController : ControllerBase
{
    private readonly ILogger<StoreController> _logger;
    private readonly WebHost.ClientApi.Characters.ICharactersRepository _chars;

    public StoreController(ILogger<StoreController> logger, WebHost.ClientApi.Characters.ICharactersRepository chars)
    {
        _logger = logger;
        _chars = chars;
    }

    public sealed record FrameInfo(uint ChassisId, string Name, string Archetype, string Description);

    /// <summary>The ten advanced frames (research/BATTLEFRAME_MASTER_MATRIX.md), with their archetype.</summary>
    public static readonly IReadOnlyList<FrameInfo> Frames =
    [
        new(76133, "Firecat", "Assault", "Sets the battlefield ablaze: fire damage over time and area denial."),
        new(76132, "Tigerclaw", "Assault", "Closes in fast and strikes hard with high burst damage."),
        new(76331, "Mammoth", "Dreadnaught", "A walking fortress that shields allies and absorbs punishment."),
        new(76332, "Rhino", "Dreadnaught", "Heavy brawler built for close-range devastation."),
        new(76335, "Dragonfly", "Biotech", "Dedicated healer that keeps the whole squad in the fight."),
        new(76336, "Recluse", "Biotech", "Drains enemies with poison and life-leech."),
        new(76333, "Nighthawk", "Recon", "Long-range marksman with devastating precision."),
        new(76334, "Raptor", "Recon", "Cloaked sniper that hunts from the shadows."),
        new(76338, "Bastion", "Engineer", "Fortifies positions with turrets and barriers."),
        new(76337, "Electron", "Engineer", "Chains electrical damage through groups of enemies."),
    ];

    public const int InventoryExpansionProductId = 1000;

    /// <summary>products.json as the Dashboard reads it (active/approved/featured, name, lowest_price,
    /// best_discount, overview_image, sdb_id, sdb_type).</summary>
    [HttpGet]
    [Route("products.json")]
    [Route("store/products.json")]
    [Route("api/v1/products.json")]
    [Produces("application/json")]
    public ActionResult<List<StoreProduct>> GetProducts()
    {
        var host = (Request != null && !string.IsNullOrWhiteSpace(Request.Host.Value)) ? Request.Host.Value : "localhost:4406";
        var scheme = Request?.Scheme == "https" ? "https" : "http";
        var products = Frames.Select(f => new StoreProduct
        {
            Id = (int)f.ChassisId,
            Name = f.Name + " Battleframe",
            Description = f.Description,
            LowestPrice = (int)StoreCatalog.FrameRedBeanPrice,
            SdbId = (int)f.ChassisId,
            SdbType = "battleframe",
            OverviewImage = $"{scheme}://{host}/icons/store/frame_{f.ChassisId}.png",
        }).ToList();
        products.Add(new StoreProduct
        {
            Id = InventoryExpansionProductId,
            Name = "Inventory Expansion",
            Description = "+10 inventory slots.",
            LowestPrice = (int)StoreCatalog.InventoryExpansionPrices[0],
            SdbId = InventoryExpansionProductId,
            SdbType = "inventory_expansion",
            OverviewImage = $"{scheme}://{host}/icons/store/inventory_expansion.png",
        });
        products.Add(new StoreProduct
        {
            Id = (int)StoreCatalog.GliderPadProductId,
            Name = "Cherub Glider Pad",
            Description = "A deployable glider pad: launch yourself into the air and glide.",
            LowestPrice = (int)StoreCatalog.GliderPadPrice,
            SdbId = (int)StoreCatalog.GliderPadItemId,
            SdbType = "item",
            OverviewImage = $"{scheme}://{host}/icons/store/inventory_expansion.png",
        });
        return Ok(products);
    }

    /// <summary>Wallet, owned frames and the next inventory expansion for the page.</summary>
    [HttpGet]
    [Route("api/v1/characters/{characterId}/store/state")]
    [Produces("application/json")]
    public ActionResult State(string characterId)
    {
        var ch = ulong.TryParse(characterId, out var id) ? _chars?.GetCharacter(id) : null;
        if (ch == null)
        {
            return NotFound(new { message = "Unknown character." });
        }

        // owned frames: the per-frame loadouts the game server saves (LoadoutGear keys) plus "battleframe" unlocks
        var owned = ReadUnlocks(ch, "battleframe");
        try
        {
            if (ch.ExtensionData != null && ch.ExtensionData.TryGetValue("LoadoutGear", out var gear) && gear.ValueKind == JsonValueKind.Object)
            {
                owned.AddRange(gear.EnumerateObject().Select(o => uint.TryParse(o.Name, out var c) ? c : 0).Where(c => c != 0));
            }
        }
        catch (Exception)
        {
        }

        owned = owned.Distinct().ToList();

        // Mission 1025 "Access the Red Bean Store": tell the game server the store was opened (ignored when offline).
        try
        {
            if (TransactionBridgeClient.IsGameServerAlive())
            {
                TransactionBridgeClient.StoreOpened(id);
            }
        }
        catch (Exception)
        {
        }

        int expansions = ReadUnlocks(ch, StoreCatalog.InventoryExpansionUnlockGroup).Count;
        return Ok(new
        {
            red_beans = ch.RedBeans,
            crystite = ch.Crystite,
            owned_frames = owned,
            expansions_owned = expansions,
            next_expansion_price = expansions < StoreCatalog.InventoryExpansionPrices.Length ? (int)StoreCatalog.InventoryExpansionPrices[expansions] : 0,
            online = TransactionBridgeClient.IsGameServerAlive(),
        });
    }

    /// <summary>Purchase. Body {product_id}. The game server charges the live wallet and grants the frame/expansion;
    /// the character must be in the world (its inventory belongs to the game server).</summary>
    [HttpPost]
    [Route("api/v1/characters/{characterId}/store/buy")]
    [Produces("application/json")]
    public ActionResult BuyProduct(string characterId, [FromBody] BuyProductReq req)
    {
        if (req == null || !ulong.TryParse(characterId, out var charId) || charId == 0)
        {
            return BadRequest(new { code = "ERR_INVALID_REQUEST", message = "Invalid request." });
        }

        uint productId = req.ProductId != 0 ? req.ProductId : req.SdbId;
        if (!TransactionBridgeClient.IsGameServerAlive())
        {
            return StatusCode(503, new { code = "ERR_GAME_SERVER_UNAVAILABLE", message = "The game server is offline." });
        }

        TransactionBridgeReply reply;
        if (Frames.Any(f => f.ChassisId == productId))
        {
            reply = TransactionBridgeClient.PurchaseFrame(charId, productId, "redbeans");
        }
        else if (productId == StoreCatalog.GliderPadProductId)
        {
            reply = TransactionBridgeClient.TradePurchase(charId, StoreCatalog.GliderPadProductId, 0);
        }
        else if (productId == InventoryExpansionProductId)
        {
            // the game server only sells the next expansion in order; find it without charging for a wrong one
            reply = TransactionBridgeReply.Unavailable(string.Empty, "No expansion left.");
            reply.Code = "ERR_EXPANSION_MAXED";
            for (uint i = 1; i <= StoreCatalog.InventoryExpansionPrices.Length; i++)
            {
                reply = TransactionBridgeClient.TradePurchase(charId, StoreCatalog.InventoryExpansionProductBase + i, 0);
                if (reply.Code != "ERR_EXPANSION_ORDER")
                {
                    break;
                }
            }
        }
        else
        {
            return BadRequest(new { code = "ERR_PRODUCT_UNKNOWN", message = "This product is not sold." });
        }

        if (!reply.Success)
        {
            var message = reply.Code switch
            {
                "ERR_NOT_CONNECTED" => "Enter the world with this character to shop.",
                "ERR_FRAME_OWNED" => "You already own this battleframe.",
                "CURRENCY_EXCHANGE_BAD_REDBEANS" or "ERR_INSUFFICIENT_FUNDS" => "Not enough Red Beans.",
                "ERR_EXPANSION_MAXED" or "ERR_PRODUCT_UNKNOWN" => "All inventory expansions are already owned.",
                _ => reply.Message,
            };
            return BadRequest(new { code = reply.Code, message });
        }

        _logger.LogInformation("Store purchase: char {Char} product {Product}", charId, productId);
        return Ok(new { success = true, product_id = productId });
    }

    public class BuyProductReq
    {
        public uint ProductId { get; set; }

        /// <summary>Older page builds sent sdb_id.</summary>
        public uint SdbId { get; set; }
    }

    private static List<uint> ReadUnlocks(WebHost.ClientApi.Characters.Models.Character ch, string group)
    {
        try
        {
            if (ch.ExtensionData != null && ch.ExtensionData.TryGetValue("Unlocks", out var unlocks) &&
                unlocks.ValueKind == JsonValueKind.Object && unlocks.TryGetProperty(group, out var ids) && ids.ValueKind == JsonValueKind.Array)
            {
                return ids.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => e.GetUInt32()).ToList();
            }
        }
        catch (Exception)
        {
        }

        return [];
    }

    // ─── Art and fonts ────────────────────────────────────────────────────────

    private static string? ArtDirectory()
    {
        foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "StoreArt"), Path.Combine(Directory.GetCurrentDirectory(), "StoreArt") })
        {
            if (Directory.Exists(dir))
            {
                return dir;
            }
        }

        return null;
    }

    [HttpGet]
    [Route("icons/store/{imageName}")]
    public IActionResult GetStoreIcon(string imageName)
    {
        var name = Path.GetFileName(imageName);
        var dir = ArtDirectory();
        var path = dir == null ? null : Path.Combine(dir, name);
        if (path == null || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path))
        {
            return NotFound();
        }

        return File(System.IO.File.ReadAllBytes(path), "image/png");
    }

    /// <summary>The page uses the game's own Eurostile, read from the local client install (never redistributed).</summary>
    [HttpGet]
    [Route("fonts/{fontName}")]
    public IActionResult GetFont(string fontName)
    {
        var name = Path.GetFileName(fontName);
        if (!name.StartsWith("EurostileLTStd-", StringComparison.Ordinal) || !name.EndsWith(".otf", StringComparison.Ordinal))
        {
            return NotFound();
        }

        foreach (var dir in ClientFontDirectories())
        {
            var path = Path.Combine(dir, name);
            if (System.IO.File.Exists(path))
            {
                return File(System.IO.File.ReadAllBytes(path), "font/otf");
            }
        }

        return NotFound();
    }

    private static IEnumerable<string> ClientFontDirectories()
    {
        var env = Environment.GetEnvironmentVariable("PIN_CLIENT_DIR");
        if (!string.IsNullOrEmpty(env))
        {
            yield return Path.Combine(env, "system", "gui", "fonts");
        }

        foreach (var root in new[] { @"E:\SteamLibrary\steamapps\common\Firefall", @"C:\Program Files (x86)\Steam\steamapps\common\Firefall", @"D:\SteamLibrary\steamapps\common\Firefall" })
        {
            yield return Path.Combine(root, "system", "gui", "fonts");
        }
    }

    /// <summary>Debug aid: the page reports which client bridge it found (logged once per page load).</summary>
    [HttpPost]
    [Route("api/v1/store/client_probe")]
    public ActionResult ClientProbe([FromBody] JsonElement body)
    {
        _lastProbe = body.ToString();
        _logger.LogWarning("Store page client probe: {Probe}", _lastProbe);
        return Ok();
    }

    private static string _lastProbe = string.Empty;

    [HttpGet]
    [Route("api/v1/store/client_probe")]
    public ContentResult LastProbe() => Content(_lastProbe, "application/json");

    // ─── Page ──────────────────────────────────────────────────────────────────

    [HttpGet]
    [Route("")]
    [Route("index")]
    [Route("store")]
    [Route("store/index")]
    [Route("billing/packages")]
    [Route("vip")]
    [Route("product_overview")]
    [Produces("text/html")]
    public ContentResult Index()
    {
        var focus = Request?.Query["sdb_id"].ToString() ?? string.Empty;
        var characterId = Request?.Query["characterId"].ToString() ?? string.Empty;
        if (string.IsNullOrEmpty(characterId))
        {
            // The web frame URL carries no character; with one character in the world it is the shopper.
            var online = TransactionBridgeClient.OnlineCharacters();
            if (online.Count == 1)
            {
                characterId = online[0].ToString();
            }
        }
        var catalog = Frames.Select(f => new
        {
            id = f.ChassisId, name = f.Name, archetype = f.Archetype, description = f.Description, price = StoreCatalog.FrameRedBeanPrice,
            image = $"/icons/store/frame_{f.ChassisId}.png", kind = "battleframe",
        }).Cast<object>().ToList();
        catalog.Add(new
        {
            id = (uint)InventoryExpansionProductId, name = "Inventory Expansion", archetype = "Inventory", description = "Adds 10 slots to your inventory. Expansions are bought in order.",
            price = StoreCatalog.InventoryExpansionPrices[0], image = "/icons/store/inventory_expansion.png", kind = "inventory_expansion",
        });
        catalog.Add(new
        {
            id = StoreCatalog.GliderPadProductId, name = "Cherub Glider Pad", archetype = "Gear", description = "A deployable glider pad: launch yourself into the air and glide.",
            price = StoreCatalog.GliderPadPrice, image = "/icons/store/inventory_expansion.png", kind = "glider_pad",
        });

        var html = PageTemplate
            .Replace("__CATALOG__", JsonSerializer.Serialize(catalog))
            .Replace("__FOCUS__", JsonSerializer.Serialize(WebUtility.HtmlEncode(focus)))
            .Replace("__CHARACTER__", JsonSerializer.Serialize(new string(characterId.Where(char.IsDigit).ToArray())));
        return Content(html, "text/html");
    }

    // The client's embedded browser is an old WebKit: no CSS grid/flex gap, no fetch/arrow functions/let.
    // Layout uses inline-blocks and the script is plain ES5 with XMLHttpRequest.
    private const string PageTemplate = """
<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8" />
<title>Red Bean Store</title>
<style>
@font-face { font-family: 'FFDemi'; src: url('/fonts/EurostileLTStd-Demi.otf'); }
@font-face { font-family: 'FFBold'; src: url('/fonts/EurostileLTStd-Bold.otf'); }
@font-face { font-family: 'FFWide'; src: url('/fonts/EurostileLTStd-BoldEx2.otf'); }
html, body { margin: 0; padding: 0; height: 100%; background: transparent; overflow: hidden; }
body { font-family: 'FFDemi', 'Arial Narrow', Arial, sans-serif; color: #d7e3ea; font-size: 13px; }
#wrap { position: absolute; left: 50%; top: 50%; width: 1000px; height: 620px; margin: -310px 0 0 -500px;
        background: rgba(8, 13, 18, 0.94); border: 1px solid #1f3a48; box-shadow: 0 0 30px rgba(0,0,0,0.8); }
#title { height: 34px; line-height: 34px; text-align: center; font-family: 'FFBold', Arial, sans-serif; font-size: 16px;
         color: #8fa6b2; border-bottom: 1px solid #1a2a33; background: rgba(15, 24, 31, 0.9); letter-spacing: 1px; }
#close { position: absolute; right: 10px; top: 0; height: 34px; line-height: 34px; font-size: 18px; color: #8fa6b2; cursor: pointer; }
#close:hover { color: #fff; }
#side { position: absolute; left: 0; top: 35px; bottom: 34px; width: 200px; border-right: 1px solid #1a2a33; padding-top: 8px; }
.cat { margin: 0 8px 4px 8px; height: 30px; line-height: 30px; padding-left: 12px; cursor: pointer;
       background: #123142; color: #c9d6dd; border: 1px solid #1d4a60; font-size: 13px; }
.cat:hover { background: #17405a; color: #fff; }
.cat.on { background: #1b5f7d; color: #ffd36a; border-color: #2bc4e6; }
#main { position: absolute; left: 201px; right: 0; top: 35px; bottom: 34px; overflow-y: auto; padding: 10px 6px 10px 12px; }
.card { display: inline-block; vertical-align: top; width: 240px; margin: 0 8px 12px 0; background: #0d171e; border: 1px solid #1c3340; cursor: pointer; }
.card:hover { border-color: #2bc4e6; }
.card.owned { opacity: 0.55; }
.card img { display: block; width: 240px; height: 109px; border-bottom: 1px solid #1c3340; }
.card .nm { font-family: 'FFBold', Arial, sans-serif; color: #fff; font-size: 15px; padding: 7px 10px 0 10px; text-transform: uppercase; }
.card .ty { font-size: 12px; padding: 1px 10px 6px 10px; }
.card .ft { height: 30px; line-height: 30px; padding: 0 10px; border-top: 1px solid #16262f; background: #0a1217; }
.rb { display: inline-block; width: 14px; height: 16px; vertical-align: -3px; margin-right: 5px; background: url('/icons/store/redbean.png') no-repeat; background-size: 14px 16px; }
.cy { display: inline-block; width: 14px; height: 16px; vertical-align: -3px; margin-right: 5px; background: url('/icons/store/crystite.png') no-repeat; background-size: 14px 16px; }
.price { font-family: 'FFBold', Arial, sans-serif; color: #fff; font-size: 14px; }
.tag.price { color: #fff; font-size: 14px; }
.tag { float: right; font-size: 11px; color: #2bc4e6; text-transform: uppercase; }
.Assault { color: #f28c28; } .Biotech { color: #6ecd5a; } .Dreadnaught { color: #e24a3b; } .Engineer { color: #f2c230; } .Recon { color: #3fa9f5; } .Inventory { color: #2bc4e6; }
#foot { position: absolute; left: 0; right: 0; bottom: 0; height: 33px; line-height: 33px; border-top: 1px solid #1a2a33; background: rgba(15, 24, 31, 0.9); padding: 0 14px; text-align: right; }
#foot span.w { margin-left: 18px; font-family: 'FFBold', Arial, sans-serif; color: #fff; }
#status { float: left; color: #8fa6b2; }
#detail { display: none; position: absolute; left: 201px; right: 0; top: 35px; bottom: 34px; background: #0a1117; padding: 18px; }
#detail img { width: 640px; height: 290px; border: 1px solid #1c3340; display: block; }
#detail .nm { font-family: 'FFWide', Arial, sans-serif; color: #fff; font-size: 24px; margin-top: 12px; text-transform: uppercase; }
#detail .ty { font-size: 14px; margin: 2px 0 8px 0; }
#detail .ds { color: #b8c7cf; font-size: 14px; width: 640px; line-height: 19px; }
.btn { display: inline-block; height: 32px; line-height: 32px; padding: 0 26px; margin: 16px 10px 0 0; cursor: pointer; font-family: 'FFBold', Arial, sans-serif;
       font-size: 14px; text-transform: uppercase; border: 1px solid #2bc4e6; background: #145a75; color: #fff; }
.btn:hover { background: #1b7aa0; }
.btn.buy { background: #2d8a2d; border-color: #57c157; }
.btn.buy:hover { background: #38a538; }
.btn.off { background: #2a3238; border-color: #3e4a52; color: #7d8b93; cursor: default; }
#msg { margin-top: 14px; font-size: 14px; min-height: 18px; }
#msg.ok { color: #6ecd5a; } #msg.err { color: #ff6b5b; }
</style>
</head>
<body>
<div id="wrap">
  <div id="title">RED BEAN STORE<span id="close" title="Close">&#215;</span></div>
  <div id="side">
    <div class="cat on" id="cat-all">All Products</div>
    <div class="cat" id="cat-battleframe">Battleframes</div>
    <div class="cat" id="cat-inventory_expansion">Inventory</div>
  </div>
  <div id="main"></div>
  <div id="detail">
    <img id="d-img" src="" alt="" />
    <div class="nm" id="d-name"></div>
    <div class="ty" id="d-type"></div>
    <div class="ds" id="d-desc"></div>
    <div><span class="btn buy" id="d-buy"></span><span class="btn" id="d-back">Back</span></div>
    <div id="msg"></div>
  </div>
  <div id="foot"><span id="status"></span><span class="w"><i class="rb"></i><span id="w-rb">--</span></span><span class="w"><i class="cy"></i><span id="w-cy">--</span></span></div>
</div>
<script>
var CATALOG = __CATALOG__;
var FOCUS = __FOCUS__;
var CHARACTER = __CHARACTER__;
var STATE = null;
var CURRENT = null;
var FILTER = 'all';

function el(id) { return document.getElementById(id); }
function fmt(n) { n = String(n || 0); return n.replace(/\B(?=(\d{3})+(?!\d))/g, ','); }
function xhr(method, url, body, done) {
  var r = new XMLHttpRequest();
  r.open(method, url, true);
  r.setRequestHeader('Content-Type', 'application/json');
  r.onreadystatechange = function () {
    if (r.readyState !== 4) { return; }
    var data = null;
    try { data = JSON.parse(r.responseText); } catch (e) { data = null; }
    done(r.status >= 200 && r.status < 300, data);
  };
  r.send(body ? JSON.stringify(body) : null);
}
function clientValue(name) {
  // The client exposes values and callbacks to its web frame (Mainframe.lua AddWebValue/AddWebCallback).
  var hosts = [window.Red5, window.client, window.Client, window.firefall, window.external, window.awesomium];
  for (var i = 0; i < hosts.length; i++) {
    var h = hosts[i];
    if (!h) { continue; }
    try {
      if (typeof h[name] === 'function') { return h[name](); }
      if (h[name] !== undefined) { return h[name]; }
    } catch (e) {}
  }
  if (window[name] !== undefined && typeof window[name] !== 'function') { return window[name]; }
  return null;
}
function probe() {
  var found = [];
  var std = { window: 1, document: 1, location: 1, navigator: 1, screen: 1, history: 1, console: 1, localStorage: 1, sessionStorage: 1 };
  for (var k in window) {
    try {
      if (!std[k] && typeof window[k] === 'object' && window[k] && !(window[k] instanceof Node) && k.indexOf('webkit') !== 0 && k.indexOf('on') !== 0) { found.push(k); }
    } catch (e) {}
  }
  var red5 = [];
  try { for (var r in window.Red5) { red5.push(r + ':' + typeof window.Red5[r]); } } catch (e) {}
  var info = null;
  try { info = window.Red5 && window.Red5.get_player_info ? JSON.stringify(window.Red5.get_player_info()) : null; } catch (e) { info = 'err ' + e; }
  xhr('POST', '/api/v1/store/client_probe', { ua: navigator.userAgent, objects: found.slice(0, 40), red5: red5.slice(0, 80), player_info: info, character_id: String(clientValue('character_id')), query: location.search }, function () {});
}
function closeStore() {
  var hosts = [window.Red5, window.client, window.Client, window.firefall, window.external];
  for (var i = 0; i < hosts.length; i++) {
    try { if (hosts[i] && typeof hosts[i].close_window === 'function') { hosts[i].close_window(); return; } } catch (e) {}
  }
}
function owned(p) {
  if (!STATE || p.kind !== 'battleframe') { return false; }
  for (var i = 0; i < STATE.owned_frames.length; i++) { if (STATE.owned_frames[i] === p.id) { return true; } }
  return false;
}
function priceOf(p) {
  if (p.kind === 'inventory_expansion' && STATE) { return STATE.next_expansion_price; }
  return p.price;
}
function render() {
  var html = '';
  for (var i = 0; i < CATALOG.length; i++) {
    var p = CATALOG[i];
    if (FILTER !== 'all' && p.kind !== FILTER) { continue; }
    var own = owned(p);
    var price = priceOf(p);
    html += '<div class="card' + (own ? ' owned' : '') + '" data-i="' + i + '">' +
      '<img src="' + p.image + '" alt="" />' +
      '<div class="ft"><span class="' + p.archetype + '">' + (p.kind === 'battleframe' ? p.archetype : (p.kind === 'glider_pad' ? 'Glider Pad' : '+10 Slots')) + '</span>' +
      (own ? '<span class="tag">Owned</span>' : (price ? '<span class="tag price"><i class="rb"></i>' + fmt(price) + '</span>' : '<span class="tag">Maxed</span>')) + '</div></div>';
  }
  el('main').innerHTML = html;
  var cards = el('main').getElementsByTagName('div');
  for (var c = 0; c < cards.length; c++) {
    if (cards[c].className.indexOf('card') === 0) {
      cards[c].onclick = (function (idx) { return function () { showDetail(CATALOG[idx]); }; })(parseInt(cards[c].getAttribute('data-i'), 10));
    }
  }
}
function setFilter(f) {
  FILTER = f;
  var ids = ['all', 'battleframe', 'inventory_expansion'];
  for (var i = 0; i < ids.length; i++) { el('cat-' + ids[i]).className = 'cat' + (ids[i] === f ? ' on' : ''); }
  el('detail').style.display = 'none';
  render();
}
function showDetail(p) {
  CURRENT = p;
  el('d-img').src = p.image;
  el('d-name').innerHTML = p.name;
  el('d-type').className = 'ty ' + p.archetype;
  el('d-type').innerHTML = p.kind === 'battleframe' ? p.archetype + ' Battleframe' : (p.kind === 'glider_pad' ? 'Glider Pad' : 'Inventory Expansion');
  el('d-desc').innerHTML = p.description;
  el('msg').innerHTML = '';
  el('msg').className = '';
  var b = el('d-buy');
  var price = priceOf(p);
  if (owned(p)) { b.className = 'btn off'; b.innerHTML = 'Owned'; }
  else if (!price) { b.className = 'btn off'; b.innerHTML = 'Maxed'; }
  else { b.className = 'btn buy'; b.innerHTML = 'Buy &nbsp;<i class="rb"></i>' + fmt(price); }
  el('detail').style.display = 'block';
}
function buy() {
  var p = CURRENT;
  if (!p || el('d-buy').className.indexOf('off') >= 0) { return; }
  if (!CHARACTER) { el('msg').className = 'err'; el('msg').innerHTML = 'Character not identified: reopen the store in game.'; return; }
  el('d-buy').className = 'btn off';
  el('msg').className = '';
  el('msg').innerHTML = 'Processing...';
  xhr('POST', '/api/v1/characters/' + CHARACTER + '/store/buy', { product_id: p.id }, function (ok, data) {
    el('msg').className = ok ? 'ok' : 'err';
    el('msg').innerHTML = ok ? 'Purchase complete. ' + p.name + (p.kind === 'battleframe' ? ' is now in your Battleframe Garage.' : (p.kind === 'glider_pad' ? ' is in your inventory.' : ' applied.')) : ((data && data.message) || 'Purchase failed.');
    var text = ok ? 'Purchase complete.' : ((data && data.message) || 'Purchase failed.') + (data && data.code ? ' <span style="color:#6b7b84">(' + data.code + ')</span>' : '');
    refresh(function () { showDetail(p); el('msg').className = ok ? 'ok' : 'err'; el('msg').innerHTML = text; });
  });
}
function refresh(after) {
  if (!CHARACTER) { el('status').innerHTML = 'Enter the world to shop.'; render(); if (after) { after(); } return; }
  xhr('GET', '/api/v1/characters/' + CHARACTER + '/store/state', null, function (ok, data) {
    if (ok && data) {
      STATE = data;
      el('w-rb').innerHTML = fmt(data.red_beans);
      el('w-cy').innerHTML = fmt(data.crystite);
      el('status').innerHTML = data.online ? '' : 'Game server offline: purchases are unavailable.';
    }
    render();
    if (after) { after(); }
  });
}
el('cat-all').onclick = function () { setFilter('all'); };
el('cat-battleframe').onclick = function () { setFilter('battleframe'); };
el('cat-inventory_expansion').onclick = function () { setFilter('inventory_expansion'); };
el('d-back').onclick = function () { el('detail').style.display = 'none'; };
el('d-buy').onclick = buy;
el('close').onclick = closeStore;
if (!CHARACTER) {
  var cv = clientValue('character_id');
  if (!cv) { try { var pi = window.Red5 && window.Red5.get_player_info ? window.Red5.get_player_info() : null; if (pi && pi.guid) { cv = pi.guid; } } catch (e) {} }
  if (cv) { CHARACTER = String(cv).replace(/[^0-9]/g, ''); }
}
probe();
refresh(function () {
  if (FOCUS) { for (var i = 0; i < CATALOG.length; i++) { if (String(CATALOG[i].id) === FOCUS) { showDetail(CATALOG[i]); } } }
});
</script>
</body>
</html>
""";
}

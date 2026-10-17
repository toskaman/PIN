#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Shared.Common.Economy;

/// <summary>
/// Round 6 (2026-09-28): prices and products for the web store routes, shared by the client API (catalog GETs) and the
/// game server (authoritative purchase). Sources: research/testing/ROUND6_RESEARCH_20260928.md.
/// </summary>
public static class StoreCatalog
{
    /// <summary>Client constant <c>NORMAL_PRICES.redbeans</c> (BattleframeGarage.lua); 1.0-era guides: 100 Red Beans.</summary>
    public const uint FrameRedBeanPrice = 100;

    /// <summary>Client constant <c>NORMAL_PRICES.battleframe_token</c>; guides: 10 Pilot Tokens.</summary>
    public const uint FramePilotTokenPrice = 10;

    /// <summary>Resource "Pilot Token" (lib_Wallet.lua <c>PILOT_TOKENS_ID</c>).</summary>
    public const uint PilotTokenSdbId = 78038;

    /// <summary>The ten advanced prod-1962 frames (Graviton/Arsenal/Archangel are not sold: retail availability unverified).</summary>
    public static readonly uint[] AdvancedFrames = [76132, 76133, 76331, 76332, 76335, 76336, 76333, 76334, 76338, 76337];

    /// <summary>Steam guide "Red Beans (and Store)": +10 slots for 5, 10, 15, then 25 Red Beans up to the tenth.</summary>
    public static readonly uint[] InventoryExpansionPrices = [5, 10, 15, 25, 25, 25, 25, 25, 25, 25];

    public const uint InventoryExpansionProductBase = 1000;

    /// <summary>Unlock group the client counts (Inventory.lua <c>Player.GetUnlocksByType("inventory_expansion")</c>).</summary>
    public const string InventoryExpansionUnlockGroup = "inventory_expansion";

    public const uint PerkRespecProductId = 2001;

    /// <summary>Steam guide: "Each perk change cost 1 Red Bean".</summary>
    public const uint PerkRespecPrice = 1;

    /// <summary>
    /// Items the chat UI sells for SIN channels (ChatInput.lua: 138461 SIN speaker, 138462 SIN messenger), priced in
    /// Credits. RECONSTRUCTION VALUE: no retail price recovered.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, uint> CreditItemPrices = new Dictionary<uint, uint>
    {
        [138461] = 10,
        [138462] = 10,
    };

    /// <summary>CurrencyExchange.lua: 1000 Crystite → 10 Credits, remaining 990 of the daily allowance.</summary>
    public const uint CrystitePerCredit = 100;

    public const uint DailyCreditLimit = 1000;

    public const uint CrystiteSdbId = 10;

    public const uint CreditsSdbId = 30101;

    public static bool IsFrameForSale(uint chassisId) => AdvancedFrames.Contains(chassisId);

    public static IReadOnlyList<StoreProduct> InventoryExpansions()
        => InventoryExpansionPrices.Select((price, i) => new StoreProduct(
            InventoryExpansionProductBase + (uint)i + 1, "inventory_expansion", (uint)i + 1, 1, InventoryExpansionProductBase + (uint)i + 1, price, "redbeans")).ToList();

    public static StoreProduct PerkRespec()
        => new(PerkRespecProductId, "garage_slot_perk_respec", 1, 1, PerkRespecProductId, PerkRespecPrice, "redbeans");

    /// <summary>
    /// Mission 1025 "Purchase Glider Pads" proves the Red Bean Store sold glider pads. Item 86514 is the packaged
    /// Cherub Glider Pad (ability 37123 "Open Cherub Glider Pad"). RECONSTRUCTION VALUE: retail price not recovered.
    /// </summary>
    public const uint GliderPadProductId = 2002;

    public const uint GliderPadItemId = 86514;

    public const uint GliderPadPrice = 5;

    public static StoreProduct GliderPad()
        => new(GliderPadProductId, "glider_pad", GliderPadItemId, 1, GliderPadProductId, GliderPadPrice, "redbeans");

    public static StoreProduct? ItemProduct(uint itemId)
        => CreditItemPrices.TryGetValue(itemId, out var price) ? new StoreProduct(itemId, "item", itemId, 1, itemId, price, "credit") : null;

    public static StoreProduct? Find(uint productId)
    {
        if (productId == PerkRespecProductId)
        {
            return PerkRespec();
        }

        if (productId == GliderPadProductId)
        {
            return GliderPad();
        }

        var expansion = InventoryExpansions().FirstOrDefault(p => p.Id == productId);
        return expansion ?? ItemProduct(productId);
    }
}

/// <summary>One purchasable product. <paramref name="RemoteId"/> is the expansion index, respec quantity or item id.</summary>
public sealed record StoreProduct(uint Id, string Kind, uint RemoteId, uint Quantity, uint PriceId, uint Amount, string Currency);

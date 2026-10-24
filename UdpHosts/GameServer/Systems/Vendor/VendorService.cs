#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using GameServer.StaticDB;
using Serilog;

namespace GameServer.Systems.Vendor;

/// <summary>
/// Token Vending Machine Action Enum (decoded from client binary offset 0x1b8b474).
/// </summary>
public enum TokenMachineAction : byte
{
    Roll = 0,
    Reroll = 1,
    Rickroll = 2,
    Commit = 3,
    Unknown = 4
}

/// <summary>
/// Token Vending Machine State Enum (decoded from client binary offset 0x1b8b524).
/// </summary>
public enum TokenMachineState : byte
{
    Idle = 0,
    Started = 1,
    Rolled = 2,
    Error = 3,
    Unknown = 4
}

/// <summary>
/// Handles vendor catalog queries, purchases, and token vending machine interactions.
/// </summary>
public class VendorService
{
    private readonly IShard _shard;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<uint, VendorProductsResponse> _vendorCatalogs = new();

    public VendorService(IShard shard)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<VendorService>();
    }

    /// <summary>
    /// Registers custom products for a specific vendor terminal.
    /// </summary>
    public void RegisterVendorProducts(uint vendorId, IEnumerable<VendorProduct> products, string? title = null, uint factionId = 0)
    {
        var prodList = products.ToArray();
        var catalog = new VendorProductsResponse
        {
            VendorId = vendorId,
            Id = vendorId,
            RemoteId = vendorId,
            Title = title ?? "Accord Supply Officer",
            FactionId = factionId,
            FactionDiscounts = [],
            Products = prodList
        };
        _vendorCatalogs[vendorId] = catalog;
    }

    /// <summary>
    /// Builds or retrieves the vendor product catalog for a given terminal ID.
    /// </summary>
    public VendorProductsResponse BuildVendorProductsResponse(uint terminalId)
    {
        return _vendorCatalogs.GetOrAdd(terminalId, id =>
        {
            // 1. Tenter de charger depuis les VendorTokenLootTables (Voucher Vendors)
            var tokenLootTables = SDBInterface.GetVendorTokenLootTablesByMachine(id);
            if (tokenLootTables != null && tokenLootTables.Count > 0)
            {
                var products = new List<VendorProduct>();
                uint index = 0;
                foreach (var entry in tokenLootTables)
                {
                    var items = _shard.Loot.GetAllLootTableItems(entry.LootTableId);
                    foreach (var item in items)
                    {
                        var productGuid = ((ulong)id << 32) | (index + 1);
                        var priceGuid = productGuid ^ 0xFEED;
                        
                        uint scaledQty = Math.Max(1u, (uint)Math.Round(item.Quantity * (entry.LootTableScale > 0 ? entry.LootTableScale : 1f)));

                        products.Add(new VendorProduct
                        {
                            GUID = productGuid,
                            SdbId = item.SdbId,
                            Quantity = scaledQty,
                            Duration = 0,
                            Priority = (byte)index,
                            Restrictions = [],
                            Prices = [
                                new VendorProductPrice
                                {
                                    GUID = priceGuid,
                                    CurrencyType = "item",
                                    CurrencyRemoteId = entry.KeyItemId,
                                    Amount = 1
                                }
                            ]
                        });
                        index++;
                    }
                }
                
                return new VendorProductsResponse
                {
                    VendorId = id,
                    Id = id,
                    RemoteId = id,
                    Title = "Voucher Vendor",
                    FactionId = 0,
                    FactionDiscounts = [],
                    Products = products.ToArray()
                };
            }

            // 2. Fallback sur les catalogues rÃ©gionaux hardcodÃ©s
            var (title, defaultProducts) = CreateRegionalVendorCatalog(id);
            return new VendorProductsResponse
            {
                VendorId = id,
                Id = id,
                RemoteId = id,
                Title = title,
                FactionId = 0,
                FactionDiscounts = [],
                Products = defaultProducts
            };
        });
    }

    /// <summary>
    /// Processes a purchase request from a player.
    /// </summary>
    public VendorPurchaseResponse ProcessPurchase(IPlayer player, VendorPurchaseRequest request)
    {
        var vendorId = request.ScuffedVendorID != 0 ? request.ScuffedVendorID : request.VendorRemoteID;
        var catalog = BuildVendorProductsResponse(vendorId);

        var product = catalog.Products?.FirstOrDefault(p => p.GUID == request.ProductID);
        if (product == null)
        {
            _logger.Warning(
                "Purchase rejected: product {ProductId} not found for vendor {VendorId}",
                request.ProductID,
                vendorId);

            return new VendorPurchaseResponse
            {
                Success = 0,
                ProductId = request.ProductID,
                PriceId = request.PriceID,
                VendorId = vendorId,
                Code = "ERR_PRODUCT_NOT_FOUND"
            };
        }

        var price = product.Value.Prices?.FirstOrDefault(p => p.GUID == request.PriceID)
                    ?? product.Value.Prices?.FirstOrDefault();

        var inv = player.Inventory;
        if (inv == null)
        {
            return new VendorPurchaseResponse
            {
                Success = 0,
                ProductId = request.ProductID,
                PriceId = request.PriceID,
                VendorId = vendorId,
                Code = "ERR_INVALID_PLAYER"
            };
        }

        // Deduct currency
        if (price.HasValue && price.Value.Amount > 0)
        {
            var currencySdbId = price.Value.CurrencyRemoteId != 0 ? price.Value.CurrencyRemoteId : 10; // Default to Crystite (10)
            bool paid = inv.ConsumeItemOrResource(currencySdbId, price.Value.Amount);
            if (!paid)
            {
                _logger.Information(
                    "Purchase failed for player {PlayerId}: insufficient funds ({Amount} of {Currency})",
                    player.PlayerId,
                    price.Value.Amount,
                    currencySdbId);

                return new VendorPurchaseResponse
                {
                    Success = 0,
                    ProductId = request.ProductID,
                    PriceId = request.PriceID,
                    VendorId = vendorId,
                    Code = "ERR_INSUFFICIENT_FUNDS"
                };
            }
        }

        // Grant item
        inv.AddItemOrResource(product.Value.SdbId, Math.Max(1u, product.Value.Quantity));
        inv.SendFullInventory();

        _logger.Information(
            "Player {PlayerId} purchased {Quantity}x item {SdbId} from vendor {VendorId}",
            player.PlayerId,
            product.Value.Quantity,
            product.Value.SdbId,
            vendorId);

        return new VendorPurchaseResponse
        {
            Success = 1,
            ProductId = request.ProductID,
            PriceId = request.PriceID,
            VendorId = vendorId,
            Code = "PURCHASE_SUCCESSFUL"
        };
    }

    /// <summary>
    /// Processes a token vending machine roll or commit command.
    /// </summary>
    public VendorTokenMachineResponse ProcessTokenMachineRoll(IPlayer player, VendorTokenMachineRequest request)
    {
        var action = (TokenMachineAction)request.Unk1;
        var rollIndex = request.Unk2;
        var machineId = request.Unk3;
        var keyItemId = request.Unk4;

        // Action 3 is COMMIT (finalize roll â€” client already has rewards, just ACK)
        if (action == TokenMachineAction.Commit)
        {
            return new VendorTokenMachineResponse
            {
                Unk1 = (byte)TokenMachineAction.Commit,
                Unk2 = rollIndex,
                Unk3 = machineId,
                Unk4 = keyItemId,
                Unk5 = (byte)TokenMachineState.Idle,
                Unk6 = []
            };
        }

        var inv = player.Inventory;
        if (inv != null && keyItemId != 0)
        {
            // Consume token if present
            inv.ConsumeItemOrResource(keyItemId, 1);
        }

        var lootTables = SDBInterface.GetVendorTokenLootTables(machineId, keyItemId);
        var rolledItems = new List<(uint SdbId, uint Quantity)>();

        if (lootTables != null && lootTables.Count > 0)
        {
            foreach (var entry in lootTables)
            {
                var loot = _shard.Loot.RollLootTable(entry.LootTableId);
                if (loot != null && loot.Count > 0)
                {
                    // Apply LootTableScale as a quantity multiplier (rounded, minimum 1)
                    float scale = entry.LootTableScale > 0f ? entry.LootTableScale : 1f;
                    foreach (var (sdbId, qty) in loot)
                    {
                        uint scaledQty = Math.Max(1u, (uint)Math.Round(qty * scale));
                        rolledItems.Add((sdbId, scaledQty));
                    }
                }
            }
        }

        // If no loot items resulted from loot tables, check display items as fallback
        if (rolledItems.Count == 0)
        {
            var displayItems = SDBInterface.GetVendorTokenDisplayItems(machineId, keyItemId);
            if (displayItems != null && displayItems.Count > 0)
            {
                var pick = displayItems[Random.Shared.Next(displayItems.Count)];
                rolledItems.Add((pick.ItemId, 1));
            }
            else
            {
                // General fallback: Crystite reward
                rolledItems.Add((10, 100));
            }
        }

        // Clamp to max 4 reward slots (Lua: local stop = math.min(#d_vendor_response, 4))
        var rewardItems = rolledItems.Take(4).ToList();

        // Grant rolled items to player inventory
        if (inv != null)
        {
            foreach (var (sdbId, qty) in rewardItems)
            {
                inv.AddItemOrResource(sdbId, qty);
            }

            inv.SendFullInventory();
        }

        _logger.Information(
            "Token vendor machine {MachineId} rolled {Count} items for player {PlayerId} using token {KeyItemId}",
            machineId,
            rewardItems.Count,
            player.PlayerId,
            keyItemId);

        return new VendorTokenMachineResponse
        {
            Unk1 = (byte)action,
            Unk2 = rollIndex,
            Unk3 = machineId,
            Unk4 = keyItemId,
            Unk5 = (byte)TokenMachineState.Rolled,
            Unk6 = rewardItems.Select(r => new VendorTokenThing
            {
                Unk1 = r.SdbId,
                Unk2 = r.Quantity,
                Unk3 = 0
            }).ToArray()
        };
    }

    private static (string Title, VendorProduct[] Products) CreateRegionalVendorCatalog(uint terminalId)
    {
        // Outpost-specific thematic catalogs and regional currencies per Vendor.lua:44
        string title;
        (uint sdbId, uint quantity, string currencyType, uint currencyRemoteId, uint amount)[] items;

        switch (terminalId)
        {
            case 2: // Thump Dump / Dredge Mining Outpost
                title = "Thump Dump Mining Quartermaster";
                items =
                [
                    (76331, 1, "crystite", 10, 100), // Personal Thumper
                    (76332, 1, "crystite", 10, 300), // Medium Thumper
                    (75257, 1, "crystite", 10, 150), // Crystite Resonator
                    (75772, 10, "accord_merit_point", 80404, 5), // Sonic Detonators (AMP)
                    (76228, 5, "crystite", 10, 50), // Accord Ammo Pack
                    (76164, 5, "crystite", 10, 50), // Accord Health Pack
                ];
                break;

            case 3: // Sunken Harbor Combat Depot
                title = "Sunken Harbor Combat Supplier";
                items =
                [
                    (76132, 1, "credits", 30101, 10), // Glider Pad Calldown (Credits)
                    (76132, 1, "crystite", 10, 150), // Glider Pad Calldown (Crystite)
                    (76164, 5, "crystite", 10, 50), // Accord Health Pack
                    (76228, 5, "crystite", 10, 50), // Accord Ammo Pack
                    (75772, 10, "credits", 30101, 5), // Sonic Detonators (Credits)
                    (76331, 1, "crystite", 10, 100), // Personal Thumper
                ];
                break;

            case 4: // Devil's Tusk Warfront Logistics
                title = "Devil's Tusk Warfront Logistics";
                items =
                [
                    (76332, 1, "accord_merit_point", 80404, 25), // Medium Thumper (AMP)
                    (76132, 1, "accord_merit_point", 80404, 15), // Glider Pad (AMP)
                    (76164, 10, "crystite", 10, 90), // Bulk Health Pack
                    (76228, 10, "crystite", 10, 90), // Bulk Ammo Pack
                    (75257, 2, "accord_merit_point", 80404, 10), // Resonators (AMP)
                    (75772, 20, "crystite", 10, 45), // Bulk Sonic Detonators
                ];
                break;

            case 1:
            case 60: // Copacabana Accord Command / NPE Vendor
            default:
                title = "Accord Supply Officer";
                items =
                [
                    (76331, 1, "crystite", 10, 100), // Personal Thumper
                    (76132, 1, "crystite", 10, 150), // Glider Pad Calldown
                    (76164, 5, "crystite", 10, 50), // Accord Health Pack
                    (76228, 5, "crystite", 10, 50), // Accord Ammo Pack
                    (75772, 10, "crystite", 10, 25), // Sonic Detonators
                    (75257, 1, "crystite", 10, 200), // Crystite Resonator
                    (76132, 1, "pilot_token", 78038, 1), // Glider Pad (Pilot Token)
                ];
                break;
        }

        var products = new List<VendorProduct>();
        for (uint i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var productGuid = ((ulong)terminalId << 32) | (i + 1);
            var priceGuid = productGuid ^ 0xFEED;

            products.Add(new VendorProduct
            {
                GUID = productGuid,
                SdbId = item.sdbId,
                Quantity = item.quantity,
                Duration = 0,
                Priority = (byte)i,
                Restrictions = [],
                Prices =
                [
                    new VendorProductPrice
                    {
                        GUID = priceGuid,
                        CurrencyType = item.currencyType,
                        CurrencyRemoteId = item.currencyRemoteId,
                        Amount = item.amount
                    }
                ]
            });
        }

        return (title, products.ToArray());
    }

    private static VendorProduct[] CreateDefaultVendorProducts(uint terminalId)
    {
        return CreateRegionalVendorCatalog(terminalId).Products;
    }

    public void Tick(double deltaTime, ulong currentTime, System.Threading.CancellationToken ct)
    {
        // Process time-gated components for this service
    }
}


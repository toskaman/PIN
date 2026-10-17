using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Data;
using Shared.Common.Economy;

namespace GameServer.Systems.Transactions;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): transactions executed against the player's live, server-owned state
/// (inventory, loadouts, frame progression). Web routes reach it through <see cref="TransactionBridge"/>;
/// GSS commands call it directly. Every operation validates first and mutates only on success.
/// </summary>
public static class TransactionService
{
    public const uint CrystiteSdbId = 10;

    /// <summary>Credits resource (the Red Bean exchange currency; CurrencyExchange.lua to_sdb_id 30101).</summary>
    public const uint CreditsSdbId = 30101;

    /// <summary>
    /// Adds or removes a currency on the live character: "crystite", "credits" or "redbeans". A debit fails without
    /// changing anything when the balance is insufficient. Used by web services (Red Bean exchange escrow).
    /// </summary>
    /// <summary>
    /// QA 2026-10-08 (15.10): mail rewards claimed while the character is online. The web host used to write them into
    /// characters.json, which the game server's next save of the live inventory overwrote: the claim was marked done and
    /// the reward lost.
    /// </summary>
    public static TransactionResult GrantItem(INetworkPlayer player, uint sdbId, long quantity, ulong itemId)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        if (sdbId == 0 || quantity <= 0 || quantity > uint.MaxValue)
        {
            return TransactionResult.Fail("ERR_GRANT_INVALID", "Invalid reward.");
        }

        if (itemId != 0)
        {
            if (player.Inventory.TryGetItem(itemId, out _))
            {
                return TransactionResult.Fail("ERR_GRANT_DUPLICATE", "Item already owned.");
            }

            // a market listing gives back the very item that was listed (durability, modules)
            var kept = Systems.Market.MarketEscrow.Take(itemId);
            player.Inventory.RegisterItem(itemId, kept?.SdbId ?? sdbId, kept?.Durability ?? 1000, kept?.Modules);
        }
        else
        {
            player.Inventory.AddItemOrResource(sdbId, (uint)quantity);
        }

        Systems.Persistence.InventoryAutosave.SaveNow(player);
        return TransactionResult.Ok();
    }

    /// <summary>QA 2026-10-08: removes goods from an online character (market buy orders / listings).</summary>
    public static TransactionResult ConsumeItem(INetworkPlayer player, uint sdbId, long quantity)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        if (sdbId == 0 || quantity <= 0 || quantity > uint.MaxValue)
        {
            return TransactionResult.Fail("ERR_CONSUME_INVALID", "Invalid quantity.");
        }

        if (!player.Inventory.ConsumeItemOrResource(sdbId, (uint)quantity))
        {
            return TransactionResult.Fail("ERR_NOT_ENOUGH_ITEMS", "Not enough items.");
        }

        Systems.Persistence.InventoryAutosave.SaveNow(player);
        return TransactionResult.Ok();
    }

    public static TransactionResult AdjustCurrency(INetworkPlayer player, string currency, long delta)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        if (delta == 0)
        {
            return TransactionResult.Ok();
        }

        if (currency == "redbeans")
        {
            long next = (long)player.CharacterEntity.RedBeans + delta;
            if (next < 0 || next > uint.MaxValue)
            {
                return TransactionResult.Fail("CURRENCY_EXCHANGE_BAD_REDBEANS", "Not enough Red Beans.");
            }

            player.CharacterEntity.SetRedBeans((uint)next);
            // QA 2026-10-09: saved through the autosave (which also moves its baseline). Writing the file directly made
            // the external-change merge apply the same delta a second time: a frame bought for 100 Red Beans cost 0.
            Systems.Persistence.InventoryAutosave.SaveNow(player);
            return TransactionResult.Ok();
        }

        uint sdbId = currency switch
        {
            "crystite" => CrystiteSdbId,
            "credits" => CreditsSdbId,
            _ => 0,
        };
        if (sdbId == 0 || Math.Abs(delta) > uint.MaxValue)
        {
            return TransactionResult.Fail("ERR_CURRENCY_INVALID", $"Unknown currency '{currency}'.");
        }

        // QA 2026-10-09: saved right away; a server stop before the next autosave used to lose the change.
        if (delta > 0)
        {
            player.Inventory.AddResource(sdbId, (uint)delta);
            Systems.Persistence.InventoryAutosave.SaveNow(player);
            return TransactionResult.Ok();
        }

        if (player.Inventory.ConsumeResource(sdbId, (uint)(-delta)))
        {
            Systems.Persistence.InventoryAutosave.SaveNow(player);
            return TransactionResult.Ok();
        }

        return TransactionResult.Fail(currency == "credits" ? "CURRENCY_EXCHANGE_BAD_CREDITS" : "ERR_INSUFFICIENT_FUNDS", $"Not enough {currency}.");
    }

    /// <summary>
    /// Round 6: buys an advanced battleframe (BattleFrameTerminal.lua / BattleframeGarage.lua <c>purchase_battleframe</c>):
    /// 100 Red Beans or 10 Pilot Tokens (client <c>NORMAL_PRICES</c>). Ownership is granted exactly like the SDB
    /// <c>UnlockBattleframes</c> command (loadout + persisted "battleframe" unlock); the payment is refunded if that fails.
    /// </summary>
    public static TransactionResult PurchaseFrame(INetworkPlayer player, uint chassisId, string currencyType)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        if (!StoreCatalog.IsFrameForSale(chassisId))
        {
            return TransactionResult.Fail("ERR_FRAME_NOT_FOR_SALE", $"Battleframe {chassisId} is not for sale.");
        }

        if (player.Inventory.GetLoadoutChassisIds().Contains(chassisId))
        {
            return TransactionResult.Fail("ERR_FRAME_OWNED", $"Battleframe {chassisId} is already owned.");
        }

        Func<TransactionResult> refund;
        switch (currencyType)
        {
            case "redbean":
            case "redbeans":
            {
                var debit = AdjustCurrency(player, "redbeans", -StoreCatalog.FrameRedBeanPrice);
                if (!debit.Success)
                {
                    return debit;
                }

                refund = () => AdjustCurrency(player, "redbeans", StoreCatalog.FrameRedBeanPrice);
                break;
            }

            case "battleframe_token":
            case "pilot_tokens":
                if (!player.Inventory.ConsumeResource(StoreCatalog.PilotTokenSdbId, StoreCatalog.FramePilotTokenPrice))
                {
                    return TransactionResult.Fail("ERR_INSUFFICIENT_FUNDS", $"{StoreCatalog.FramePilotTokenPrice} Pilot Tokens required.");
                }

                refund = () =>
                {
                    player.Inventory.AddResource(StoreCatalog.PilotTokenSdbId, StoreCatalog.FramePilotTokenPrice);
                    return TransactionResult.Ok();
                };
                break;
            case "free":
                return TransactionResult.Fail("ERR_FRAME_NOT_FREE", "This battleframe is not free.");
            case "trial":
                return TransactionResult.Fail("ERR_FRAME_TRIAL_UNAVAILABLE", "Battleframe trials are not offered.");
            default:
                return TransactionResult.Fail("ERR_CURRENCY_INVALID", $"Unknown currency '{currencyType}'.");
        }

        if (!player.Inventory.EnsureBattleframeLoadout(chassisId))
        {
            refund();
            return TransactionResult.Fail("ERR_FRAME_UNAVAILABLE", $"Battleframe {chassisId} has no loadout definition.");
        }

        player.CharacterEntity.GrantUnlocks("battleframe", [chassisId]);
        player.Inventory.SendFullInventory();
        // 497 "Upgrade to an Advanced Battleframe" (BUG-0118): every frame sold is an advanced frame.
        NotifyMissions(player, "advanced_battleframe");
        return TransactionResult.Ok($"Battleframe {chassisId} purchased with {currencyType}.");
    }

    /// <summary>
    /// Round 6: <c>POST trade/purchase</c> - inventory expansions (bought in order), perk respecs and the chat UI's SIN
    /// items. Prices come from <see cref="StoreCatalog"/>, never from the request.
    /// </summary>
    public static TransactionResult TradePurchase(INetworkPlayer player, uint productId, uint priceId)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        var product = StoreCatalog.Find(productId);
        if (product == null || (priceId != 0 && priceId != product.PriceId))
        {
            return TransactionResult.Fail("ERR_PRODUCT_UNKNOWN", $"Unknown product {productId}/{priceId}.");
        }

        if (product.Kind == "inventory_expansion")
        {
            int owned = player.CharacterEntity.Unlocks.TryGetValue(StoreCatalog.InventoryExpansionUnlockGroup, out var set) ? set.Count : 0;
            if (product.RemoteId != owned + 1)
            {
                return TransactionResult.Fail("ERR_EXPANSION_ORDER", $"Next inventory expansion is #{owned + 1}.");
            }
        }

        var debit = product.Currency == "redbeans"
            ? AdjustCurrency(player, "redbeans", -product.Amount)
            : AdjustCurrency(player, "credits", -product.Amount);
        if (!debit.Success)
        {
            return debit;
        }

        switch (product.Kind)
        {
            case "inventory_expansion":
                player.CharacterEntity.GrantUnlocks(StoreCatalog.InventoryExpansionUnlockGroup, [product.RemoteId]); player.Inventory.RefreshWeight();
                break;
            case "garage_slot_perk_respec":
                EconomyLedger.Update(player.CharacterId, e => e.PerkRespecsPurchased += product.Quantity);
                break;
            case "item":
                player.Inventory.CreateItem(product.RemoteId);
                break;
            case "glider_pad":
                // 1025 "Purchase Glider Pads" (Red Bean Store tutorial).
                player.Inventory.CreateItem(product.RemoteId);
                NotifyMissions(player, "purchase_glider_pad");
                break;
        }

        return TransactionResult.Ok($"Purchased {product.Kind} {product.RemoteId} for {product.Amount} {product.Currency}.");
    }

    /// <summary>
    /// Round 6: Crystite → Credits (CurrencyExchange.lua): 100 Crystite per Credit, 1000 Credits per UTC day.
    /// <paramref name="crystite"/> must be a positive multiple of 100 within today's allowance and the balance.
    /// </summary>
    public static TransactionResult ConvertCrystite(INetworkPlayer player, uint fromSdbId, uint toSdbId, long crystite, DateTime utcNow)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        if (fromSdbId != StoreCatalog.CrystiteSdbId || toSdbId != StoreCatalog.CreditsSdbId)
        {
            return TransactionResult.Fail("ERR_EXCHANGE_PAIR", "Only Crystite to Credits is offered.");
        }

        if (crystite <= 0 || crystite % StoreCatalog.CrystitePerCredit != 0)
        {
            return TransactionResult.Fail("ERR_EXCHANGE_QUANTITY", $"Quantity must be a positive multiple of {StoreCatalog.CrystitePerCredit}.");
        }

        long credits = crystite / StoreCatalog.CrystitePerCredit;
        uint remaining = EconomyLedger.RemainingCredits(EconomyLedger.Get(player.CharacterId), utcNow);
        if (credits > remaining)
        {
            return TransactionResult.Fail("ERR_EXCHANGE_LIMIT", $"Only {remaining} Credits remain in today's allowance.");
        }

        if (!player.Inventory.ConsumeResource(StoreCatalog.CrystiteSdbId, (uint)crystite))
        {
            return TransactionResult.Fail("ERR_INSUFFICIENT_FUNDS", $"Not enough Crystite ({crystite} required).");
        }

        player.Inventory.AddResource(StoreCatalog.CreditsSdbId, (uint)credits);
        string today = EconomyLedger.Today(utcNow);
        var entry = EconomyLedger.Update(player.CharacterId, e =>
        {
            if (e.Day != today)
            {
                e.Day = today;
                e.CreditsConverted = 0;
            }

            e.CreditsConverted += (uint)credits;
        });
        long left = EconomyLedger.RemainingCredits(entry, utcNow);
        return TransactionResult.Ok($"{crystite} Crystite converted to {credits} Credits.") with
        {
            Values = new Dictionary<string, long> { ["item_sdb_id"] = StoreCatalog.CreditsSdbId, ["quantity"] = credits, ["remaining"] = left },
        };
    }

    /// <summary>
    /// Perk lock-in (PerkSelection.lua LockInPerks). Round 8: mirrors the client's respec rules - every lock-in spends
    /// one perk respec while any remain; with none left, a loadout can only be locked in once its 24 h timer ran out
    /// (otherwise ERR_INSUFFICIENT_RESPECS, one of the panel's documented errors). Every lock-in restarts the timer.
    /// </summary>
    public static TransactionResult SetPerks(INetworkPlayer player, int loadoutId, IReadOnlyCollection<uint> perks, DateTime? utcNow = null)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        uint chassis = player.Inventory.GetChassisForLoadout(loadoutId);
        if (chassis == 0)
        {
            return TransactionResult.Fail("ERR_LOADOUT_NOT_OWNED", $"Loadout {loadoutId} is not owned by this character.");
        }

        uint level = player.CharacterEntity.GetFrameLevel(chassis);
        var result = PerkLoadoutRules.Validate(perks, level);
        if (!result.Success)
        {
            return result;
        }

        var now = utcNow ?? DateTime.UtcNow;
        var ledger = EconomyLedger.Get(player.CharacterId);
        bool spendRespec = EconomyLedger.RemainingPerkRespecs(ledger) > 0;
        if (!spendRespec && EconomyLedger.PerkLockRemainingSeconds(ledger, loadoutId, now) > 0)
        {
            return TransactionResult.Fail("ERR_INSUFFICIENT_RESPECS", "No perk respec left and this loadout's lock-in timer is still running.");
        }

        string loadoutKey = loadoutId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        EconomyLedger.Update(player.CharacterId, e =>
        {
            if (spendRespec)
            {
                e.PerkRespecsUsed++;
            }

            e.PerkLockIns[loadoutKey] = EconomyLedger.UnixSeconds(now);
        });

        uint pool = PerkLoadoutRules.BandwidthForLevel(level);
        player.Inventory.SetLoadoutPerks(loadoutId, perks, pool);
        player.Inventory.SetPerkRespecLock(loadoutId, (uint)EconomyLedger.PerkLockInSeconds);
        LocalCharacterPersistence.SaveFramePerks(player.CharacterId, loadoutId.ToString(System.Globalization.CultureInfo.InvariantCulture), perks);
        if (player.CharacterEntity.CurrentLoadout?.ChassisID == chassis)
        {
            player.CharacterEntity.PassivesDirty = true;
        }

        player.Inventory.SendFullInventory();

        // 866 "Gearing Up: Equipping Perks": the client slots/unslots perks locally and only the lock-in reaches the
        // server, so a lock-in proves the whole tutorial sequence (garage, perks tab, slot, unslot, slot, lock).
        NotifyMissions(player, "terminal_garage", "terminal_garage", "perk_slot", "perk_unslot", "perk_slot", "perk_lock");
        return result;
    }

    /// <summary>Mission 1025 "Access the Red Bean Store" (the web store reports the page was opened).</summary>
    public static TransactionResult StoreOpened(INetworkPlayer player)
    {
        NotifyMissions(player, "red_bean_store");
        return TransactionResult.Ok();
    }

    /// <summary>Raises mission UI events, one advance per event (BUG-0108).</summary>
    private static void NotifyMissions(INetworkPlayer player, params string[] events)
    {
        var missions = player?.AssignedShard?.Missions;
        if (missions == null)
        {
            return;
        }

        foreach (var e in events)
        {
            missions.HandleClientUIEvent(player, e);
        }
    }

    public static TransactionResult UnlockSlot(INetworkPlayer player, uint frameId, uint slotId)
    {
        if (player?.CharacterEntity == null || player.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        if (!player.Inventory.GetLoadoutChassisIds().Contains(frameId))
        {
            return TransactionResult.Fail("ERR_FRAME_NOT_OWNED", $"Battleframe {frameId} is not owned.");
        }

        return SlotUnlockRules.CanUnlock(slotId, player.CharacterEntity.GetFrameLevel(frameId));
    }

    /// <summary>Repairs owned items to full durability, debiting Crystite atomically (all or nothing).</summary>
    public static TransactionResult Repair(INetworkPlayer player, IReadOnlyCollection<ulong> itemGuids)
    {
        if (player?.Inventory == null)
        {
            return TransactionResult.Fail("ERR_NOT_CONNECTED", "Character is not in the world.");
        }

        if (itemGuids == null || itemGuids.Count == 0 || itemGuids.Count > 100)
        {
            return TransactionResult.Fail("ERR_REPAIR_INVALID", "Between 1 and 100 items per repair request.");
        }

        var toRepair = new List<ulong>();
        uint total = 0;
        foreach (var guid in itemGuids.Distinct())
        {
            if (!player.Inventory.TryGetItem(guid, out var item))
            {
                return TransactionResult.Fail("ERR_ITEM_NOT_OWNED", $"Item {guid} is not owned.");
            }

            uint cost = RepairRules.Cost(item.SdbId, item.Durability);
            if (cost > 0)
            {
                toRepair.Add(guid);
                total += cost;
            }
        }

        if (total > 0 && !player.Inventory.ConsumeResource(CrystiteSdbId, total))
        {
            return TransactionResult.Fail("ERR_INSUFFICIENT_FUNDS", $"Repair costs {total} Crystite.");
        }

        foreach (var guid in toRepair)
        {
            player.Inventory.SetItemDurability(guid, RepairRules.MaxDurability);
        }

        // 867 "Gearing Up: Repairing Gear" (garage → repair interface → repair), from the web garage or RepairRequest.
        NotifyMissions(player, "terminal_garage", "repair_interface", "repair");
        return TransactionResult.Ok($"Repaired {toRepair.Count} item(s) for {total} Crystite.");
    }
}

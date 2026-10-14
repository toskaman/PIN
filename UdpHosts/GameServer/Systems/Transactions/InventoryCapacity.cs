#nullable enable
using GameServer.Entities.Character;
using Shared.Common.Economy;

namespace GameServer.Systems.Transactions;

/// <summary>
/// Round 8 (2026-09-29): gear inventory capacity. Values from SDB <c>dbconfig::ConsoleVariable</c> (prod-1962):
/// <c>inventory.encumbered_base = 155</c>, <c>inventory.weight_per_expansion = 10</c>, <c>inventory.weight_per_loadout = 0</c>.
/// Each <c>inventory_expansion</c> unlock (trade product, Inventory.lua) adds 10. Retail rule (SDB text 929344): over
/// capacity the player cannot pick up items, "though item rewards will still be granted"; pickups are refused with
/// SDB text 206168. The retail speed penalty is not reproduced (no encumbrance status effect is known).
/// </summary>
public static class InventoryCapacity
{
    public const int EncumberedBase = 155;

    public const int WeightPerExpansion = 10;

    /// <summary>SDB text 206168.</summary>
    public const string InventoryFullMessage = "Unable to pick up loot while inventory is full.";

    public static int Capacity(CharacterEntity? character)
    {
        int expansions = character != null && character.Unlocks.TryGetValue(StoreCatalog.InventoryExpansionUnlockGroup, out var set) ? set.Count : 0;
        return EncumberedBase + (WeightPerExpansion * expansions);
    }

    /// <summary>True when picking up <paramref name="sdbId"/> must be refused (weighted gear while at or over capacity).</summary>
    public static bool BlocksPickup(IPlayer? player, uint sdbId)
    {
        if (player?.Inventory == null || !player.Inventory.IsWeightedGear(sdbId))
        {
            return false;
        }

        return player.Inventory.GetGearWeight() >= Capacity(player.CharacterEntity);
    }
}

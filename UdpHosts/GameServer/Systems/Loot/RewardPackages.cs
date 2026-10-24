using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.StaticDB;

namespace GameServer.Systems.Loot;

/// <summary>
/// Round 26 (ACT-107, APPROXIMATION_REGISTER "Reward packages"): payout of reward-screen packages whose original server
/// parameters are lost. The binding is reconstructed from the client static DB, not recovered:
/// 143125 "Arsenal Compensation Package" (ability 41856, text "a full set of Level 40 Epic gear") opens the two loot
/// tables named after it - 8189 "Arsenal Compensation Epic Gear" (RollMode 2, seven level-40 pieces of seven different
/// subtypes at probability 100: all of them) and 8190 "Arsenal Compensation Epic Aux Weapon" (RollMode 0, five level-40
/// aux weapon variants at weight 1: one of them).
/// The roll happens in ShowRewardScreen (before cooldown/consumption, so an invalid table refuses with nothing spent);
/// the grant happens in ConsumeItem, in the same step that removes the package.
/// </summary>
public static class RewardPackages
{
    internal sealed record Policy(uint AbilityId, uint TitleTextId, uint[] LootTables);

    internal static readonly Dictionary<uint, Policy> Policies = new()
    {
        [143125] = new(41856, 959592, [8189, 8190]),
    };

    /// <summary>Epic, on the DisplayRewards 0 (salvage) .. 5 (legendary) scale.</summary>
    public const byte EpicQuality = 4;

    /// <summary>RewardScreen.lua c_LockBoxScreenType: plays the lockbox effect, then opens the reward menu.</summary>
    public const byte LockBoxScreenType = 4;

    public static bool HasPayout(uint abilityId, uint itemSdbId)
        => Policies.TryGetValue(itemSdbId, out var policy) && policy.AbilityId == abilityId;

    /// <summary>
    /// Rolls the package's tables. False (and nothing to grant) when any table is missing, uses an unsupported roll
    /// mode, or names an item that does not exist: a package is either paid in full or refused.
    /// </summary>
    public static bool TryRoll(uint itemSdbId, Random rng, out List<(uint SdbId, uint Quantity)> grants)
    {
        grants = [];
        if (!Policies.TryGetValue(itemSdbId, out var policy))
        {
            return false;
        }

        foreach (var tableId in policy.LootTables)
        {
            var table = SDBInterface.GetLootTable(tableId);
            var entries = SDBInterface.GetLootTableItemDist((ushort)tableId).Where(e => e.ItemdropId != 0 && e.Probability > 0).ToList();
            if (table == null || entries.Count == 0)
            {
                grants.Clear();
                return false;
            }

            switch (table.RollMode)
            {
                case 2: // every entry
                    grants.AddRange(entries.Select(e => (e.ItemdropId, Quantity(e.MinQuantity, e.MaxQuantity, rng))));
                    break;
                case 0: // one weighted entry
                {
                    var roll = rng.Next(entries.Sum(e => (int)e.Probability));
                    var pick = entries.First(e => (roll -= e.Probability) < 0);
                    grants.Add((pick.ItemdropId, Quantity(pick.MinQuantity, pick.MaxQuantity, rng)));
                    break;
                }

                default:
                    grants.Clear();
                    return false;
            }
        }

        if (grants.Any(g => SDBInterface.GetRootItem(g.SdbId) == null))
        {
            grants.Clear();
            return false;
        }

        return grants.Count > 0;
    }

    /// <summary>Adds the rolled rewards to the owner's inventory and shows them on the client reward screen.</summary>
    public static void Deliver(CharacterEntity owner, uint itemSdbId, IReadOnlyList<(uint SdbId, uint Quantity)> grants)
    {
        var inventory = owner.Player?.Inventory;
        if (inventory == null)
        {
            return;
        }

        foreach (var (sdbId, quantity) in grants)
        {
            inventory.AddItemOrResource(sdbId, quantity);
        }

        Serilog.Log.Information("Reward package {Package} opened by {Character}: {Rewards}", itemSdbId, owner.EntityId,
            string.Join(", ", grants.Select(g => $"{g.SdbId}x{g.Quantity}")));

        if (!owner.IsPlayerControlled || owner.Player.NetChannels == null)
        {
            return;
        }

        owner.Player.NetChannels[ChannelType.ReliableGss].SendMessage(new DisplayRewards
        {
            TitleTextId = Policies.TryGetValue(itemSdbId, out var policy) ? policy.TitleTextId : 0,
            Stats = [],
            Rewards1 = grants.Select(g => new RewardInfoData { SdbId = g.SdbId, Quantity = (ushort)Math.Min(g.Quantity, ushort.MaxValue) }).ToArray(),
            Rewards2 = [],
            Reputations = [],
            ScreenType = LockBoxScreenType,
            DisplayQuality = EpicQuality,
        }, owner.EntityId);
    }

    private static uint Quantity(ushort min, ushort max, Random rng)
    {
        var lo = Math.Max((ushort)1, min);
        var hi = Math.Max(lo, max);
        return (uint)rng.Next(lo, hi + 1);
    }
}

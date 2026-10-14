using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

/// <summary>
/// AUDIT: shared execution of the unlock commands. What each command grants comes from
/// <see cref="ReconstructedUnlocks"/> (evidence-based reconstruction of the missing server parameters). Unlocks are
/// granted to the player targets of the chain, else to the initiating/self player, stored per UnlocksUpdate group,
/// sent to the client and persisted. GrantOwnerItem ("item" group) adds the item to the owner's inventory instead.
/// Commands with no reconstructed parameters pass without granting anything (logged once per command type).
/// </summary>
public static class UnlockCommandHelper
{
    private static readonly ConcurrentDictionary<string, bool> Warned = new();

    public static void Execute(ICommand command, Context context, string group, ref CommandResult result)
    {
        var entry = ReconstructedUnlocks.Get(command.Id);
        if (entry == null || entry.Ids.Count == 0)
        {
            if (Warned.TryAdd(command.GetType().Name, true))
            {
                Serilog.Log.Information("{Command}: no reconstructed parameters for command {Id} (retail server data not available); nothing granted", command.GetType().Name, command.Id);
            }

            result.SetPass();
            return;
        }

        foreach (var player in Recipients(context))
        {
            if (entry.Group == "item")
            {
                foreach (var id in entry.Ids)
                {
                    if (entry.Quantity < 0)
                    {
                        // combine ingredient taken from the owner
                        if (player.Player?.Inventory?.ConsumeItemOrResource(id, (uint)-entry.Quantity) == true && id == context.ItemSdbId)
                        {
                            context.ItemConsumed = true; // the activating item itself is an ingredient
                        }
                    }
                    else
                    {
                        player.Player?.Inventory?.AddItemOrResource(id, (uint)entry.Quantity);
                    }
                }
            }
            else
            {
                uint expires = entry.DurationSeconds > 0 ? (uint)System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (uint)entry.DurationSeconds : 0;
                player.GrantUnlocks(entry.Group, entry.Ids, expires);
            }
        }

        result.SetPass();
    }

    public static IEnumerable<CharacterEntity> Recipients(Context context)
    {
        var fromTargets = context.Targets?.OfType<CharacterEntity>().Where(c => c.IsPlayerControlled).Distinct().ToList() ?? [];
        if (fromTargets.Count > 0)
        {
            return fromTargets;
        }

        if (context.Initiator is CharacterEntity { IsPlayerControlled: true } initiator)
        {
            return [initiator];
        }

        if (context.Self is CharacterEntity { IsPlayerControlled: true } self)
        {
            return [self];
        }

        return [];
    }
}

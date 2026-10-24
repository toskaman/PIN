using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class ConsumeItemCommand : Command, ICommand
{
    private readonly ConsumeItemCommandDef Params;

    public ConsumeItemCommand(ConsumeItemCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // AUDIT FIX: the server-side def carries no parameters (only its id), and the previous implementation consumed
        // the item whose SDB id equals the *command id*, i.e. an unrelated item (or nothing). The command consumes the
        // item that triggered this execution (the consumable / charge-based module the player activated), once.
        var caller = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity;
        if (context.ItemConsumed || context.ItemSdbId == 0 || caller?.Player?.Inventory == null)
        {
            result.SetPass();
            return;
        }

        if (!caller.Player.Inventory.ConsumeItemOrResource(context.ItemSdbId, 1))
        {
            Logger.Information("{Command} {CommandId}: {Character} does not own item {Item}", nameof(ConsumeItemCommand), Params.Id, caller, context.ItemSdbId);
            result.SetFail();
            return;
        }

        context.ItemConsumed = true;

        // Round 26: a package's rolled rewards are granted in the same step that removes it (cooldown already passed).
        if (context.PendingPackageRewards is { Count: > 0 } packageRewards && ReferenceEquals(caller, context.Initiator))
        {
            context.PendingPackageRewards = null;
            Loot.RewardPackages.Deliver(caller, context.ItemSdbId, packageRewards);
        }

        // Round 9: Heart Candy (Spicy 141809 / Honey 141811 / Valentine 85824 candies buff the targeted player) feeds
        // the "Heart Candy buffed X other players" seasonal bounties.
        if (context.ItemSdbId is 141809 or 141811 or 85824 && caller.Player is INetworkPlayer candyPlayer
            && context.Targets.Any(t => t is CharacterEntity other && other != caller && other.IsPlayerControlled))
        {
            context.Shard?.Missions?.OnEncounterCompleted(candyPlayer, "heart candy buffed", "buff x other players");
        }

        result.SetPass();
    }
}

using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class ShowRewardScreenCommand : Command, ICommand
{
    private ShowRewardScreenCommandDef Params;

    public ShowRewardScreenCommand(ShowRewardScreenCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // Round 26: packages with a reconstructed payout roll it here (nothing is spent yet); ConsumeItem grants it
        // together with the package removal and shows the screen. Without a valid roll the chain stops: package kept.
        if (context.ItemSdbId != 0 && Loot.RewardPackages.HasPayout(context.AbilityId, context.ItemSdbId))
        {
            var owner = context.Initiator as CharacterEntity;
            if (owner?.Player?.Inventory?.HasItemOrResource(context.ItemSdbId) != true
                || !Loot.RewardPackages.TryRoll(context.ItemSdbId, System.Random.Shared, out var grants))
            {
                result.SetFail(StatusCode.PINUnresolvedReward);
                return;
            }

            context.PendingPackageRewards = grants;
            result.SetPass();
            return;
        }

        // AUDIT FIX: the reward screen message was sent with null arrays, which threw NullReferenceException in
        // IAeroExtensions.SerializeToMemory for every locker/reward-box/cache consumable (223 abilities in the runtime audit).
        var message = new DisplayRewards()
        {
            Stats = [],
            Rewards1 = [],
            Rewards2 = [],
            Reputations = [],
        };

        foreach (var target in context.Targets)
        {
            if (target is not CharacterEntity { IsPlayerControlled: true } character)
            {
                continue;
            }

            character.Player.NetChannels[ChannelType.ReliableGss].SendMessage(message, character.EntityId);
        }

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
    }
}
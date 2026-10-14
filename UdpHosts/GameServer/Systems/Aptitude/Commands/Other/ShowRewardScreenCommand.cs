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
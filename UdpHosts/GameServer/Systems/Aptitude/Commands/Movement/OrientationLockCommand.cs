using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;
using Shared.Udp;

namespace GameServer.Systems.Aptitude.Commands.Movement;

public class OrientationLockCommand : Command, ICommand
{
    private OrientationLockCommandDef Params;

    public OrientationLockCommand(OrientationLockCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Self;

        if (target is CharacterEntity)
        {
            context.Actives[this] = null;
        }

        result.SetPass();
        return;
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        // Retail 2016-11-15 capture (Charge 35366): the server ends the client's predicted orientation lock with
        // ForcedMovementCancelled {CommandId = 1635109 (this OrientationLock), ShortTime} when effect 15253 ends,
        // ~0.6 s after the ApplyFreeze cancel. Without it the client keeps the camera locked forever.
        if (context.Self is CharacterEntity { IsPlayerControlled: true } character && character.Player != null)
        {
            var message = new ForcedMovementCancelled
            {
                CommandId = Params.Id,
                ShortTime = unchecked((ushort)(context.Shard.CurrentTime + context.ClientClockOffset)),
            };
            character.Player.NetChannels[ChannelType.ReliableGss].SendMessage(message, character.EntityId);
        }
    }
}
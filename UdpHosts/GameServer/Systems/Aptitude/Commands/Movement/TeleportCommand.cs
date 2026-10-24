using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Movement;

/// <summary>
/// AUDIT: implemented (no server parameters). Moves Self to the current target (Teleport Beacon exit, Emergency
/// Response ally). Without a target the teleport is aimed by the caster's client, which reports its new position.
/// </summary>
public class TeleportCommand : Command, ICommand
{
    private TeleportCommandDef Params;

    public TeleportCommand(TeleportCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && context.Targets.TryPeek(out var target) && target != null && !ReferenceEquals(target, c))
        {
            c.SetPosition(target.Position);
            if (c.IsPlayerControlled && c.Player?.NetChannels != null)
            {
                var msg = new AeroMessages.GSS.Character.Event.ForcedMovement
                {
                    Data = new AeroMessages.GSS.ForcedMovementData
                    {
                        Type = 1,
                        Unk1 = 0,
                        HaveUnk2 = 0,
                        Params1 = new AeroMessages.GSS.ForcedMovementType1Params { Position = target.Position, Direction = c.AimDirection, Velocity = System.Numerics.Vector3.Zero, Time = context.Shard.CurrentTime + 1 }
                    },
                    ShortTime = context.Shard.CurrentShortTime
                };
                if (c.Player.NetChannels.TryGetValue(global::GameServer.ChannelType.ReliableGss, out var ch))
                {
                    ch.SendMessage(msg, c.EntityId);
                }
            }
        }

        result.SetPass();
    }
}

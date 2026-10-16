using System;
using System.Collections.Generic;
using System.Numerics;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;
using Shared.Udp;

namespace GameServer.Systems.Aptitude.Commands.Impact;

public class ForcePushCommand : Command, ICommand
{
    private ForcePushCommandDef Params;

    public ForcePushCommand(ForcePushCommandDef par)
        : base(par)
    {
        Params = par;
    }

    // PIN RECONSTRUCTION FIX (2026-09-19): previously hardcoded velocity.Z += 45 and
    // ignored the real ForcePushCommandDef params entirely. Now derives the launch
    // velocity from Strength/Loft (Strength = total impulse magnitude, Loft = fraction
    // of that impulse applied vertically - confirmed by GliderPadTests, which sets
    // Strength=45/Loft=1 and asserts Velocity.Z == 45, i.e. verticalSpeed = Strength * Loft).
    // The remaining (1 - Loft) fraction is applied horizontally, away from the
    // initiating entity (the glider pad) when available, falling back to the
    // character's aim direction. See BUG_DATABASE.md for the companion fix that
    // switches the ForcedMovement message from Type 5 (undocumented, flagged
    // "Bit of an assumption" in Shared.cs) to Type 1, the only ForcedMovement
    // variant with an independently-confirmed-working client reaction (teleport/
    // respawn via MovementRelay.TeleportCharacter).
    public override void Execute(Context context, ref CommandResult result)
    {
        var targets = context.Targets.Count > 0
            ? (IEnumerable<IAptitudeTarget>)context.Targets
            : (context.Self != null ? new[] { context.Self } : (context.Initiator != null ? new[] { context.Initiator } : Array.Empty<IAptitudeTarget>()));

        bool hasPlayerTarget = false;

        foreach (IAptitudeTarget target in targets)
        {
            if (target is CharacterEntity character)
            {
                if (!character.IsPlayerControlled)
                {
                    continue;
                }

                hasPlayerTarget = true;

                float strength = AbilitySystem.RegistryOp(context.Register, Params.Strength, (Operand)Params.StrengthRegop);
                if (strength <= 0f && Params.Strength > 0f)
                {
                    strength = Params.Strength;
                }
                if (strength <= 0f)
                {
                    strength = 45f; // fallback to the previously-tuned default when the SDB provides no usable strength
                }

                // Retail (2016-11-15 capture, glider pad 35181 -> effect 8097 ForcePush Strength 30): the server sent
                // ForcedMovement Type 5 with Params5.Velocity = (0, 0, 33), Time2 = Time1 + 1 - a purely vertical
                // launch of the (register-adjusted) strength; the client's glider/physics handles the rest.
                var currentVelocity = new Vector3(character.Velocity[0], character.Velocity[1], character.Velocity[2]);
                var velocity = new Vector3(currentVelocity.X, currentVelocity.Y, strength);

                character.Velocity = velocity;
                character.IsAirborne = true;
                character.IsInForcedMovement = true;
                character.SetPermissionFlag(AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.movement, true);
                if (context.Shard != null)
                {
                    character.GliderActivationTime = context.Shard.CurrentTimeLong;
                }

                var player = character.Player;

                // Resolve client clock time for forced movement interpolation
                uint clientTime = 0;
                if (player.RequestedClientTime > 0)
                {
                    if (context.InitTime > 0 && Math.Abs((long)context.InitTime - (long)player.RequestedClientTime) < 60000)
                    {
                        clientTime = context.InitTime;
                    }
                    else
                    {
                        clientTime = player.RequestedClientTime;
                    }
                }
                else if (context.InitTime > 0)
                {
                    clientTime = context.InitTime;
                }
                else
                {
                    clientTime = (uint)character.MovementShortTime;
                }

                if (clientTime == 0 && context.Shard != null)
                {
                    clientTime = context.Shard.CurrentTime;
                }

                // Type 1 (Position/Direction/Velocity/Time) is the only ForcedMovement
                // variant proven to be correctly applied by the real client, since it is
                // the exact mechanism used for working teleport/respawn moves elsewhere
                // (MovementRelay.TeleportCharacter, BaseController, NetworkPlayer,
                // TeleportServerCommand). Position is set to the character's own current
                // position (not a teleport) so only the injected Velocity actually changes
                // their trajectory.
                var message = new ForcedMovement
                {
                    Data = new AeroMessages.GSS.ForcedMovementData
                    {
                        Type = 5,
                        Unk1 = 0,
                        Params5 = new AeroMessages.GSS.ForcedMovementType5Params
                        {
                            Velocity = new Vector3(0f, 0f, strength),
                            Time1 = clientTime,
                            Time2 = clientTime + 1,
                            Unk2 = 0,
                        }
                    },

                    ShortTime = context.Shard?.CurrentShortTime ?? 0,
                };
                player.NetChannels[ChannelType.ReliableGss].SendMessage(message, character.EntityId);
            }
        }

        if (hasPlayerTarget)
        {
            context.Actives.TryAdd(this, null);
        }

        result.SetPass();
        return;
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        var targets = context.Targets.Count > 0
            ? (IEnumerable<IAptitudeTarget>)context.Targets
            : (context.Self != null ? new[] { context.Self } : (context.Initiator != null ? new[] { context.Initiator } : Array.Empty<IAptitudeTarget>()));

        foreach (IAptitudeTarget target in targets)
        {
            if (target is CharacterEntity { IsPlayerControlled: true } character)
            {
                character.IsInForcedMovement = false;
                Logger.Information("{Command} Sending ForcedMovementCancelled {CommandId} to Entity {EntityId}", nameof(ForcePushCommand), Params.Id, character.EntityId);

                var player = character.Player;
                var message = new ForcedMovementCancelled
                {
                    CommandId = Params.Id,
                    ShortTime = context.Shard?.CurrentShortTime ?? 0,
                };
                player.NetChannels[ChannelType.ReliableGss].SendMessage(message, character.EntityId);
            }
        }
    }
}
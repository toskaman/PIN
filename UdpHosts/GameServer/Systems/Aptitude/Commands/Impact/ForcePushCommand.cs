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

                float loft = Params.Loft > 0f ? Math.Clamp(Params.Loft, 0f, 1f) : 1f; // default to a pure-vertical launch if unspecified
                float verticalSpeed = strength * loft;
                float horizontalSpeed = strength * (1f - loft);

                Vector3 horizontalDir = Vector3.Zero;
                if (context.Initiator is IAptitudeTarget initiator && !ReferenceEquals(initiator, character))
                {
                    var toTarget = character.Position - initiator.Position;
                    toTarget.Z = 0;
                    if (toTarget.LengthSquared() > 0.0001f)
                    {
                        horizontalDir = Vector3.Normalize(toTarget);
                    }
                }
                if (horizontalDir == Vector3.Zero && character.AimDirection != Vector3.Zero)
                {
                    var aimFlat = character.AimDirection;
                    aimFlat.Z = 0;
                    if (aimFlat.LengthSquared() > 0.0001f)
                    {
                        horizontalDir = Vector3.Normalize(aimFlat);
                    }
                }

                var currentVelocity = new Vector3(character.Velocity[0], character.Velocity[1], character.Velocity[2]);
                var velocity = new Vector3(
                    currentVelocity.X + (horizontalDir.X * horizontalSpeed),
                    currentVelocity.Y + (horizontalDir.Y * horizontalSpeed),
                    currentVelocity.Z + verticalSpeed);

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
                        Type = 1,
                        Unk1 = Params.Id,
                        Params1 = new AeroMessages.GSS.ForcedMovementType1Params
                        {
                            Position = character.Position,
                            Direction = character.AimDirection != Vector3.Zero ? character.AimDirection : Vector3.UnitY,
                            Velocity = velocity,
                            Time = clientTime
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
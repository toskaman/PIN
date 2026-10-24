using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Extensions;
using GameServer.Forensics;
using GameServer.Protocol;
using GameServer.Systems.Aptitude.Commands.Duration;
using GameServer.Systems.Aptitude.Commands.Interaction;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.Aptitude.Commands.Self;

namespace GameServer.Systems.MovementRelay;

public class MovementRelay
{
    /// <summary>QA 2026-10-15 (Charge pitch lock): send Velocity-only confirmations like retail.</summary>
    public static bool ConfirmVelocityOnly { get; set; } = false; // true broke server teleports (machines sweep 90/267, Round 22k)

    private readonly IShard _shard;
    private readonly ConcurrentDictionary<ulong, long> _lastWaypointCheck = new();

    public MovementRelay(IShard shard)
    {
        _shard = shard;
    }

    public void TeleportCharacter(INetworkClient client, Entities.Character.CharacterEntity character, Vector3 destination, Vector3? facing = null)
    {
        character.BeginServerTeleport(destination);
        character.SetPosition(destination);
        character.Velocity = Vector3.Zero;
        _shard.Physics?.UpdateEntity(character);
        var forcedMove = new ForcedMovement
        {
            Data = new ForcedMovementData
            {
                Type = 1,
                Unk1 = 0,
                HaveUnk2 = 0,
                Params1 = new ForcedMovementType1Params
                {
                    Position = destination,
                    Direction = facing ?? (character.AimDirection != Vector3.Zero ? character.AimDirection : Vector3.UnitY),
                    Velocity = Vector3.Zero,
                    Time = _shard.CurrentTime + 1
                }
            },
            ShortTime = _shard.CurrentShortTime
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(forcedMove, character.EntityId);
    }

    public void CharacterMovementInput(INetworkClient client, IEntity entity, AeroMessages.GSS.Character.Command.MovementInput input)
    {
        var character = entity as Entities.Character.CharacterEntity;

        // Update our data based on the clients input
        var poseData = input.PoseData;
        var posRotState = poseData.PosRotState;
        bool hasPosRot = poseData.MovementType.HasFlag(MovementDataType.PosRotState);

        // Anti-void safety guard: check if character fell below ground or into the void
        bool isVoidFall = false;
        if (hasPosRot)
        {
            isVoidFall = posRotState.Pos.Z < -50.0f ||
                (_shard.ZoneId == 448 && posRotState.Pos.Z < 350.0f &&
                 posRotState.Pos.X >= -600.0f && posRotState.Pos.X <= -200.0f &&
                 posRotState.Pos.Y >= -600.0f && posRotState.Pos.Y <= -200.0f);
        }

        if (isVoidFall)
        {
            var spawnPos = new Vector3(-380.0f, -428.0f, 428.5f);
            if (character.Player is INetworkPlayer netPlayer && netPlayer.CurrentZone != null)
            {
                var outpostId = netPlayer.FindClosestAvailableOutpost(netPlayer.CurrentZone, netPlayer.CurrentOutpostId);
                if (outpostId != 0 && _shard.Outposts.TryGetValue(netPlayer.CurrentZone.ID, out var outposts) && outposts.TryGetValue(outpostId, out var op))
                {
                    spawnPos = op.RandomSpawnPoint.Position;
                }
                else if (netPlayer.CurrentZone.POIs != null && netPlayer.CurrentZone.POIs.TryGetValue("spawn", out var poiSpawn))
                {
                    spawnPos = poiSpawn;
                }
            }

            TeleportCharacter(client, character, spawnPos);
            return;
        }

        character.SetPoseData(poseData, input.ShortTime);

        // Record a sample so the pose can be interpolated/predicted between updates
        character.RecordMovementSample(new MovementSample
        {
            ShortTime = input.ShortTime,
            Position = hasPosRot ? posRotState.Pos : character.Position,
            Orientation = hasPosRot ? posRotState.Rot : character.Orientation,
            Velocity = poseData.Velocity,
            MovementState = hasPosRot ? posRotState.MovementState : character.MovementState,
            HorizontalInput = input.HorizontalInput,
            VerticalInput = input.VerticalInput,
            InputFlags = input.InputFlags
        });

        bool sendJumpActioned = poseData.TimeSinceLastJump < character.TimeSinceLastJump; // Compare the old value before updating
        character.TimeSinceLastJump = poseData.TimeSinceLastJump;

        character.IsAirborne = poseData.GroundTimePositiveAirTimeNegative < 0;

        var movementStateValue = hasPosRot ? posRotState.MovementState : character.MovementState;
        character.MovementStateContainer.MovementStateValue = (ushort)movementStateValue;

        // Restore ground movement if character landed while glider state or glider permissions were active
        bool hasGliderActive = (character.Character_CombatController != null && character.Character_CombatController.GliderProfileIdProp != 0) ||
                               (character.CurrentPermissions.TryGetValue(PermissionFlagsData.CharacterPermissionFlags.glider, out var isGliding) && isGliding);
        bool launchGraceActive = character.GliderActivationTime > 0 && _shard.CurrentTimeLong < character.GliderActivationTime + 4000 && poseData.GroundTimePositiveAirTimeNegative <= 250;

        // Case A: Character landed on ground (GroundTimePositiveAirTimeNegative > 0) and is no longer in active glider flight.
        // Also handles GliderStalling-on-ground: client reports GliderStalling during a hard landing but GroundTimePositiveAirTimeNegative
        // is already positive — the glider lock must still be released or the player permanently loses movement.
        bool isGroundedLanding = hasGliderActive
            && (!launchGraceActive || poseData.GroundTimePositiveAirTimeNegative > 500)
            && poseData.GroundTimePositiveAirTimeNegative > 0
            && character.MovementStateContainer.Movestate is not (Movestate.Glider or Movestate.GliderThrusters);

        // Case B: Character intentionally dropped out of glider wings in mid-air.
        // Explicit parentheses prevent C# operator-precedence issues with the 'is ... or' pattern chain.
        bool isMidAirDrop = hasGliderActive
            && !launchGraceActive
            && character.IsAirborne
            && (character.MovementStateContainer.Movestate is Movestate.Falling
                || character.MovementStateContainer.Movestate is Movestate.Jetpack
                || character.MovementStateContainer.Movestate is Movestate.JetpackSprint);

        if (isGroundedLanding || isMidAirDrop)
        {
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider, false);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider_hud, false);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.jetpack, true);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.movement, true);
            character.SetGliderProfileId(0);
            character.GliderActivationTime = 0;

            var activeEffects = character.GetActiveEffects();
            foreach (var effectState in activeEffects)
            {
                if (effectState?.Effect != null)
                {
                    if (effectState.Effect.DurationChain?.Commands.Any(c => c is AirborneDurationCommand) == true ||
                        effectState.Effect.ApplyChain?.Commands.Any(c => c is ModifyPermissionCommand or SetGliderParametersCommand) == true)
                    {
                        _shard.Abilities.DoRemoveEffect(effectState);
                    }
                }
            }

            ForensicInstrumentor.OnGliderLand(character, _shard);
        }

        // Update with physics
        _shard.Physics?.UpdateEntity(character);

        // Confirm the pose with the client
        var confirmedPose = new ConfirmedPoseUpdate
        {
            PoseData = new MovementPoseData
            {
                ShortTime = input.ShortTime,
                // Retail 2016-11-15 capture: the owner's ConfirmedPoseUpdate is Velocity-only while the client is
                // authoritative; PosRotState (a server correction) only appears around forced movement (Charge).
                MovementType = ConfirmVelocityOnly ? MovementDataType.Velocity : MovementDataType.PosRotState,
                WaterLevelAndDesc = poseData.WaterLevelAndDesc,
                PosRotState = new MovementPosRotState
                            {
                                Pos = character.Position,
                                Rot = character.Orientation,
                                MovementState = movementStateValue
                            },
                Velocity = character.Velocity,
                JetpackEnergy = poseData.JetpackEnergy,
                GroundTimePositiveAirTimeNegative = poseData.GroundTimePositiveAirTimeNegative, // Somehow affects gravity
                TimeSinceLastJump = poseData.TimeSinceLastJump,
                HaveDebugData = 0
            },
            NextShortTime = unchecked((ushort)(input.ShortTime + 90)) // This value has to be in the future, nobody cares why.
        };
        client.NetChannels[ChannelType.UnreliableGss].SendMessage(confirmedPose, character.EntityId);

        // Forward update to remote clients
        BroadcastCharacterPose(character, sendJumpActioned, input.ShortTime);

        // Check zone border transitions for playing characters
        if (character.Player is { Status: IPlayer.PlayerStatus.Playing })
        {
            _shard.ZoneTransitions?.ProcessPlayerMovement(character.Player, character.Position);

            // Responsive mission waypoint proximity check (up to 4 times per second for smooth checkpoint triggers)
            if (_shard.Missions != null && character.Player is INetworkPlayer netPlayer)
            {
                var now = (long)_shard.CurrentTimeLong;
                if (!_lastWaypointCheck.TryGetValue(netPlayer.PlayerId, out var lastCheck) || now - lastCheck >= 250)
                {
                    _lastWaypointCheck[netPlayer.PlayerId] = now;
                    _shard.Missions.CheckWaypointProximity(netPlayer, character.Position);
                }

                // If player activates jumpjets or performs jump, notify movement objectives (e.g. Jumpjet Introduction)
                if (sendJumpActioned || character.IsAirborne || character.MovementStateContainer.Movestate is Movestate.Jetpack or Movestate.JetpackSprint)
                {
                    _shard.Missions.HandleClientUIEvent(netPlayer, "jumpjet");
                }
            }

            // Cancel channeled interaction if player walked away from target
            if (character.InteractionTarget is BaseEntity interactEntity && character.InteractionTimer != null)
            {
                var maxDist = (interactEntity.Interaction?.Radius > 0 ? interactEntity.Interaction.Radius : 5.0f) + 2.0f;
                if (System.Numerics.Vector3.Distance(character.Position, interactEntity.Position) > maxDist)
                {
                    EndInteractionCommand.CompleteInteraction(_shard, character, interactEntity, 0);
                }
            }

            // Close terminal UI if player walked away from authorized terminal
            if (character.AuthorizedTerminal.TerminalType != 0 && character.AuthorizedTerminal.TerminalEntityId != 0)
            {
                var termId = character.AuthorizedTerminal.TerminalEntityId;
                if (_shard.Entities.TryGetValue(termId, out var termEntity) ||
                    _shard.Entities.TryGetValue(termId & 0xffffffffffffff00, out termEntity))
                {
                    if (System.Numerics.Vector3.Distance(character.Position, termEntity.Position) > 8.0f)
                    {
                        character.SetAuthorizedTerminal(new AeroMessages.GSS.Character.Controller.AuthorizedTerminalData { TerminalType = 0, TerminalId = 0, TerminalEntityId = 0 });
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Sends the current pose of a character to all playing clients.
    ///     The AI engine also uses this method for server-moved NPCs.
    /// </summary>
    public void BroadcastCharacterPose(Entities.Character.CharacterEntity character, bool sendJumpActioned = false, ushort jumpShortTime = 0)
    {
        const float MaxBroadcastRadiusSquared = 400.0f * 400.0f;

        // Keep the physics body in sync for server-moved characters (AI).
        // ProcessMovementInput does this for players, but no code did it
        // for NPCs. NPC hitboxes then stayed at their spawn position.
        _shard.Physics?.UpdateEntity(character);

        var currentPose = new CurrentPoseUpdate
        {
            Data = new AeroMessages.GSS.CurrentPoseUpdateData
            {
                Flags = 0x00,
                ShortTime = character.MovementShortTime,
                UnkAlwaysPresent = 0x79,
                MovementState = (ushort)character.MovementState,
                Position = character.Position,
                Rotation = character.Orientation,
                Aim = character.AimDirection,
            }
        };

        currentPose.SerializeToMemory(out var serializedPose);
        var hasWireId = WireIds.TryGetGssWireIds(typeof(CurrentPoseUpdate), _shard.Settings.GssProtocolVersion, out var typecode, out var messageId);

        var charPos = character.Position;
        var charEntityId = character.EntityId;

        foreach (var remoteClient in _shard.Clients.Values)
        {
            if (remoteClient.Status.Equals(IPlayer.PlayerStatus.Playing))
            {
                // Skip broadcasting player's own movement back to themselves
                if (remoteClient.CharacterId != 0 && remoteClient.CharacterId == charEntityId)
                {
                    continue;
                }

                // Spatial distance culling
                if (remoteClient.CharacterEntity != null)
                {
                    if (System.Numerics.Vector3.DistanceSquared(charPos, remoteClient.CharacterEntity.Position) > MaxBroadcastRadiusSquared)
                    {
                        continue;
                    }
                }

                if (sendJumpActioned)
                {
                    remoteClient.NetChannels[ChannelType.UnreliableGss].SendMessage(new JumpActioned { ShortTime = jumpShortTime }, charEntityId);
                }

                if (hasWireId)
                {
                    remoteClient.NetChannels[ChannelType.UnreliableGss].SendGssPreSerialized(charEntityId, messageId, typecode, serializedPose);
                }
                else
                {
                    remoteClient.NetChannels[ChannelType.UnreliableGss].SendMessage(currentPose, charEntityId);
                }
            }
        }
    }

    /// <summary>
    ///     Sends the current pose of a vehicle to all playing remote clients.
    /// </summary>
    public void BroadcastVehiclePose(Entities.Vehicle.VehicleEntity vehicle)
    {
        const float MaxBroadcastRadiusSquared = 400.0f * 400.0f;
        var vehiclePos = vehicle.Position;
        var vehicleEntityId = vehicle.EntityId;

        var currentPose = new AeroMessages.GSS.Vehicle.Event.CurrentPoseUpdate
        {
            Data = new AeroMessages.GSS.CurrentPoseUpdateData
            {
                Flags = 0x00,
                ShortTime = _shard.CurrentShortTime,
                UnkAlwaysPresent = 0x79,
                MovementState = unchecked((ushort)0xd000),
                Position = vehicle.Position,
                Rotation = vehicle.Orientation,
                Aim = vehicle.AimDirection,
            }
        };

        currentPose.SerializeToMemory(out var serializedPose);
        var hasWireId = WireIds.TryGetGssWireIds(typeof(AeroMessages.GSS.Vehicle.Event.CurrentPoseUpdate), _shard.Settings.GssProtocolVersion, out var typecode, out var messageId);

        var controllingPlayerId = vehicle.ControllingPlayer?.PlayerId ?? 0;

        foreach (var remoteClient in _shard.Clients.Values)
        {
            if (remoteClient.Status.Equals(IPlayer.PlayerStatus.Playing))
            {
                // Driver already simulates the vehicle locally
                if (remoteClient.PlayerId != 0 && remoteClient.PlayerId == controllingPlayerId)
                {
                    continue;
                }

                // Spatial distance culling
                if (remoteClient.CharacterEntity != null)
                {
                    if (System.Numerics.Vector3.DistanceSquared(vehiclePos, remoteClient.CharacterEntity.Position) > MaxBroadcastRadiusSquared)
                    {
                        continue;
                    }
                }

                if (hasWireId)
                {
                    remoteClient.NetChannels[ChannelType.UnreliableGss].SendGssPreSerialized(vehicleEntityId, messageId, typecode, serializedPose);
                }
                else
                {
                    remoteClient.NetChannels[ChannelType.UnreliableGss].SendMessage(currentPose, vehicleEntityId);
                }
            }
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, Vector3> _lastVehiclePosition = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, float> _groupTravelMeters = new();

    /// <summary>
    /// Round 26: "Group Bounty Globetrotter" (travel N meters in a vehicle with your bounty group) - every squad member
    /// aboard the vehicle is credited the distance the vehicle covered. Jumps over 200 m (teleports) are ignored.
    /// </summary>
    private void TrackGroupVehicleDistance(Entities.Vehicle.VehicleEntity vehicle, Vector3 position)
    {
        var previous = _lastVehiclePosition.TryGetValue(vehicle.EntityId, out var last) ? last : position;
        _lastVehiclePosition[vehicle.EntityId] = position;
        var meters = Vector3.Distance(previous, position);
        if (meters <= 0.01f || meters > 200f || _shard.Missions == null)
        {
            return;
        }

        var riders = vehicle.Occupants.Values.Select(seat => seat.Occupant as CharacterEntity)
            .Append(vehicle.ControllingPlayer?.CharacterEntity).Where(c => c is { SquadId: not 0 }).Distinct();
        foreach (var rider in riders)
        {
            if (rider!.Player is not INetworkPlayer player)
            {
                continue;
            }

            var total = _groupTravelMeters.AddOrUpdate(player.PlayerId, meters, (_, m) => m + meters);
            if (total >= 1f)
            {
                var whole = (uint)total;
                _groupTravelMeters[player.PlayerId] = total - whole;
                _shard.Missions.OnPlayerStat(player, Systems.Missions.MissionStat.GroupVehicleDistance, whole);
            }
        }
    }

    public void VehicleMovementInput(INetworkClient client, IEntity entity, AeroMessages.GSS.Vehicle.Command.MovementInput input)
    {
        if (entity is not Entities.Vehicle.VehicleEntity vehicle || !vehicle.Alive)
        {
            return;
        }

        var driver = vehicle.ControllingPlayer?.CharacterEntity;
        if (driver == null || !driver.CanDriveVehicle)
        {
            return;
        }

        TrackGroupVehicleDistance(vehicle, input.Position);
        vehicle.SetPoseData(input);

        // Update with physics
        _shard.Physics?.UpdateEntity(vehicle);

        BroadcastVehiclePose(vehicle);

        if (vehicle.ControllingPlayer?.CharacterEntity != null)
        {
            var character = vehicle.ControllingPlayer.CharacterEntity;
            character.SetPosition(input.Position);
            character.SetOrientation(input.Rotation);
            character.Velocity = vehicle.Velocity;
            character.AimDirection = input.Direction;
            CharacterMovementInput(client, character, new AeroMessages.GSS.Character.Command.MovementInput()
            {
                ShortTime = client.AssignedShard.CurrentShortTime,
                PoseData = new MovementPoseData()
                {
                    ShortTime = client.AssignedShard.CurrentShortTime,
                    MovementType = MovementDataType.PosRotState,
                    WaterLevelAndDesc = 0,
                    PosRotState = new MovementPosRotState()
                    {
                        Pos = input.Position,
                        Rot = input.Rotation,
                        MovementState = unchecked((short)0xd000)
                    },
                    Velocity = vehicle.Velocity,
                    JetpackEnergy = 0x639c,
                    GroundTimePositiveAirTimeNegative = 0,
                    TimeSinceLastJump = character.TimeSinceLastJump,
                    HaveDebugData = 0
                }
            });
        }

        foreach (var seat in vehicle.Occupants.Values)
        {
            if (seat.Occupant is CharacterEntity passenger && passenger != vehicle.ControllingPlayer?.CharacterEntity)
            {
                passenger.SetPosition(input.Position);
                passenger.SetOrientation(input.Rotation);
                passenger.Velocity = vehicle.Velocity;
                passenger.AimDirection = input.Direction;
                passenger.MovementState = unchecked((short)0xd000);
                passenger.MovementShortTime = _shard.CurrentShortTime;

                passenger.RecordMovementSample(new MovementSample
                {
                    ShortTime = _shard.CurrentShortTime,
                    Position = input.Position,
                    Orientation = input.Rotation,
                    Velocity = vehicle.Velocity,
                    MovementState = unchecked((short)0xd000),
                    HorizontalInput = 0,
                    VerticalInput = 0,
                    InputFlags = 0
                });

                if (passenger.Player?.NetChannels != null && passenger.Player.NetChannels.ContainsKey(ChannelType.UnreliableGss))
                {
                    var confirmedPose = new ConfirmedPoseUpdate
                    {
                        PoseData = new MovementPoseData
                        {
                            ShortTime = _shard.CurrentShortTime,
                            MovementType = MovementDataType.PosRotState,
                            WaterLevelAndDesc = 0,
                            PosRotState = new MovementPosRotState
                            {
                                Pos = input.Position,
                                Rot = input.Rotation,
                                MovementState = unchecked((short)0xd000)
                            },
                            Velocity = vehicle.Velocity,
                            JetpackEnergy = 0x639c,
                            GroundTimePositiveAirTimeNegative = 0,
                            TimeSinceLastJump = passenger.TimeSinceLastJump,
                            HaveDebugData = 0
                        },
                        NextShortTime = unchecked((ushort)(_shard.CurrentShortTime + 90))
                    };
                    passenger.Player.NetChannels[ChannelType.UnreliableGss].SendMessage(confirmedPose, passenger.EntityId);
                }

                BroadcastCharacterPose(passenger, false, _shard.CurrentShortTime);
            }
        }
    }
}
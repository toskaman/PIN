using System;
using System.Linq;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Vehicle;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata.Encounters;
using GameServer.Systems.Encounters;
using GameServer.Systems.World;
using GameServer.Systems.Encounters.Encounters;
using Serilog;

namespace GameServer.Systems.Aptitude.Commands.Interaction;

public class EndInteractionCommand : ICommand
{
    protected readonly ILogger Logger = Log.ForContext<EndInteractionCommand>();

    public EndInteractionCommand(uint id)
    {
        Id = id;
    }

    public uint Id { get; set; }

    public void Execute(Context context, ref CommandResult result)
    {
        var character = context.Self as CharacterEntity;
        if (character == null && context.Targets.Count > 0)
        {
            character = context.Targets.Peek() as CharacterEntity;
        }

        if (character == null)
        {
            Logger.Warning("{Command} {CommandId} Called with bad state. Target Count: {TargetCount}, Self {Self}", nameof(EndInteractionCommand), Id, context.Targets.Count, context.Self);
            result.SetFail(StatusCode.PINError);
            return;
        }

        if (character.InteractionTarget == null)
        {
            // Already ended or completed by timer
            result.SetPass();
            return;
        }

        var interactionEntity = (BaseEntity)character.InteractionTarget;
        var durationMs = interactionEntity.Interaction?.DurationMs ?? 0;

        byte percent = 100;
        if (durationMs > 0 && character.InteractionStartTime > 0)
        {
            var elapsed = context.Shard.CurrentTime - character.InteractionStartTime;
            if (elapsed < durationMs)
            {
                percent = (byte)Math.Clamp((elapsed * 100) / durationMs, 0, 99);
            }
        }

        CompleteInteraction(context.Shard, character, interactionEntity, percent, context.ExecutionId);

        result.SetPass();
        return;
    }

    public static void CompleteInteraction(IShard shard, CharacterEntity character, BaseEntity interactionEntity, byte percent, Guid? executionId = null)
    {
        if (character == null || interactionEntity == null)
        {
            return;
        }

        character.CancelInteractionTimer();
        character.SetInteractionTarget(null);
        character.SetEmote(new EmoteData { Id = 0, Time = shard.CurrentTime });
        shard.EntityMan?.FlushChanges(character);

        if (character.IsPlayerControlled && character.Player != null)
        {
            var message = new InteractionCompleted { Percent = percent };
            character.Player.NetChannels[ChannelType.ReliableGss].SendMessage(message, character.EntityId);
        }

        // If interaction was cancelled or aborted before 100%, do not execute completion callbacks
        if (percent < 100)
        {
            return;
        }

        using var missionBurst = global::GameServer.Systems.Missions.MissionService.ActionBurst();
        if (character.IsPlayerControlled && character.Player is INetworkPlayer netPlayer)
        {
            shard.Missions?.HandleClientUIEvent(netPlayer, "interact");
        }

        if (interactionEntity.Encounter is { Instance: IInteractionHandler encounter })
        {
            encounter.OnInteraction(character, interactionEntity);
        }

        if (interactionEntity.Encounter is { SpawnDef: { } spawnData })
        {
            shard.EncounterMan.Factory.SpawnEncounter(spawnData, character);
        }

        var abilityId = interactionEntity.Interaction?.CompletedAbilityId ?? 0;
        if (abilityId != 0 && shard.Abilities != null)
        {
            shard.Abilities.HandleActivateAbility(
                shard,
                (IAptitudeTarget)interactionEntity,
                abilityId,
                shard.CurrentTime,
                new AptitudeTargets(character),
                executionId);
        }

        var interactionType = interactionEntity.Interaction?.Type;

        if (interactionType == InteractionType.Vehicle && interactionEntity is VehicleEntity vehicle)
        {
            vehicle.AddOccupant(character);
        }

        if (interactionEntity is DeployableEntity deployable)
        {
            if (deployable.Type == 3046 || deployable.Type == 2243 || deployable.Type == 2245 || deployable.Type == 2137 || (deployable.Type >= 2758 && deployable.Type <= 2776))
            {
                character.SetAuthorizedTerminal(new AuthorizedTerminalData
                {
                    TerminalType = 15, // ARC_JOB_BOARD
                    TerminalId = 0,
                    TerminalEntityId = interactionEntity.AeroEntityId.Backing
                });

                if (character.Player is INetworkPlayer netPlayerTerminal)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerTerminal, "terminal_interact");
                    shard.Missions?.HandleClientUIEvent(netPlayerTerminal, "terminal_ARC_JOB_BOARD");
                    Systems.Missions.ArcJobService.SendBoard(netPlayerTerminal, shard, interactionEntity.AeroEntityId.Backing, interactionEntity.Position);
                }
            }
            else if (deployable.Type == 44 || deployable.Type == 467 || deployable.Type == 3708)
            {
                character.SetAuthorizedTerminal(new AuthorizedTerminalData
                {
                    TerminalType = 4, // GARAGE (Loadout / Equip Weapons & Modules)
                    TerminalId = 0,
                    TerminalEntityId = interactionEntity.AeroEntityId.Backing
                });

                if (character.Player is INetworkPlayer netPlayerGarage)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerGarage, "terminal_interact");
                    shard.Missions?.HandleClientUIEvent(netPlayerGarage, "terminal_garage");
                    shard.Missions?.HandleClientUIEvent(netPlayerGarage, "terminal_4");
                    shard.Missions?.HandleClientUIEvent(netPlayerGarage, "garage");
                }
            }
            else if (deployable.Type == 395 || deployable.Type == 1 || deployable.Type == 3717 || deployable.Type == 2144)
            {
                character.SetAuthorizedTerminal(new AuthorizedTerminalData
                {
                    TerminalType = 8, // LOADOUT_SELECTOR (Battleframe Station / Class Change)
                    TerminalId = 0,
                    TerminalEntityId = interactionEntity.AeroEntityId.Backing
                });

                if (character.Player is INetworkPlayer netPlayerStation)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerStation, "terminal_interact");
                    shard.Missions?.HandleClientUIEvent(netPlayerStation, "terminal_battleframe_station");
                    shard.Missions?.HandleClientUIEvent(netPlayerStation, "terminal_8");
                    shard.Missions?.HandleClientUIEvent(netPlayerStation, "battleframe_station");
                }
            }
            else if (deployable.Type is 291 or 152 or 360 or 367 or 405 or 406 or 407 or 408 or 409 or 410 or 411 or 412 or 413 or 414 or 455 or 535 or 536 or 558 or 571 or 775 or 776 or 1023 or 108 or 1271 or 1344 or 1349 or 1375 or 1563 or 1652 or 1771 or 1772 or 1773 or 1774 or 1775 or 2145 or 2254 or 2425 or 2742 or 3200 or 3201 or 3215 or 3578 or 3689 or 3757)
            {
                // PIN RECONSTRUCTION FIX (BUG-0076): reveal this zone's map on SIN uplink.
                MapUnlocks.Grant(shard, character, shard.ZoneId);

                // Play 3D Audio Feedback (SoundEvent 2920559314 = SIN Uplink activation)
                var soundMsg = new AeroMessages.GSS.Generic.PlaySoundIdAtLocation
                {
                    Unk1 = 2920559314L,
                    Position = deployable.Position
                };
                if (shard.Clients != null)
                {
                    foreach (var client in shard.Clients.Values)
                    {
                        if (client is { CharacterEntity: not null })
                        {
                            if (System.Numerics.Vector3.Distance(client.CharacterEntity.Position, deployable.Position) < 150.0f)
                            {
                                client.NetChannels?[ChannelType.ReliableGss]?.SendMessage(soundMsg, deployable.EntityId);
                            }
                        }
                    }
                }

                if (character.Player is INetworkPlayer netPlayerSin)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerSin, "interact");
                    shard.Missions?.HandleClientUIEvent(netPlayerSin, "sin_uplink");
                    shard.Missions?.HandleClientUIEvent(netPlayerSin, "sin_tower");
                    shard.Missions?.HandleClientUIEvent(netPlayerSin, "terminal_sin");

                    if (deployable.Type is 3200 or 3201 or 2742 or 3757 or 2254 or 2425)
                    {
                        shard.Missions?.HandleClientUIEvent(netPlayerSin, "terminal_interact");
                        shard.Missions?.HandleClientUIEvent(netPlayerSin, "server_core");
                        shard.Missions?.HandleClientUIEvent(netPlayerSin, "sin_relay");
                        shard.Missions?.HandleClientUIEvent(netPlayerSin, "relay_antenna");
                        shard.Missions?.HandleClientUIEvent(netPlayerSin, "sin_server_core");
                    }

                    netPlayerSin.SendChat("[A.E.R.O.] SIN Uplink synchronized. Local cartography and POIs mapped.", ChatChannel.SinMessenger);
                }
            }
            else if (deployable.Type == 372 || deployable.Type == 1369 || deployable.Type == 2122 || deployable.Type == 3646 || deployable.Type == 3033)
            {
                if (character.Player is INetworkPlayer netPlayerGlider)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerGlider, "glider");
                    shard.Missions?.HandleClientUIEvent(netPlayerGlider, "glider_pad");
                    shard.Missions?.HandleClientUIEvent(netPlayerGlider, "interact");

                    // PIN RECONSTRUCTION FIX (BUG-0071): launch the player into the air and deploy glider wings
                    LaunchGlider(shard, netPlayerGlider, character);

                    // PIN RECONSTRUCTION FIX (BUG-0071): launching from a pad that starts a ring
                    // course now actually spawns the rings, instead of the "Fly Through the Rings"
                    // objective silently completing off this same pad interaction.
                    StartGliderRingCourse(shard, netPlayerGlider, deployable.Position);
                }
            }
            else if (deployable.Type == 2102)
            {
                // Chosen Strifebringer (dbcharacter::Deployable 2102, interact-completed ability 38635
                // "Strifebringer Disabled"): mission 472 "Plant Explosives on Chosen Strifebringers (n/3)".
                // Each strifebringer counts once per player.
                if (character.Player is INetworkPlayer netPlayerStrife
                    && StrifebringersPlanted.GetOrAdd(netPlayerStrife.PlayerId, _ => new System.Collections.Concurrent.ConcurrentDictionary<ulong, byte>()).TryAdd(deployable.EntityId, 0))
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerStrife, "strifebringer_explosive");
                }
            }
            else if (deployable.Type == 156 || deployable.Type == 157)
            {
                character.SetAuthorizedTerminal(new AuthorizedTerminalData
                {
                    TerminalType = 11, // Molecular Printer
                    TerminalId = 0,
                    TerminalEntityId = interactionEntity.AeroEntityId.Backing
                });

                if (character.Player is INetworkPlayer netPlayerPrinter)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerPrinter, "terminal_interact");
                    shard.Missions?.HandleClientUIEvent(netPlayerPrinter, "terminal_printer");
                    shard.Missions?.HandleClientUIEvent(netPlayerPrinter, "printer");
                    shard.Missions?.HandleClientUIEvent(netPlayerPrinter, "interact");
                }
            }
            else if (deployable.Type == 2738 || deployable.Type == 2740 || deployable.Type == 2741)
            {
                if (character.Player is INetworkPlayer netPlayerAmmo)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerAmmo, "resupply");
                    shard.Missions?.HandleClientUIEvent(netPlayerAmmo, "ammo_resupply");
                    shard.Missions?.HandleClientUIEvent(netPlayerAmmo, "interact");
                }
            }
            else if (IsDoorAuthorizationTerminal(deployable.Type) || deployable.Type == 3396 || deployable.Type == 3397 || deployable.Type == 3905 || deployable.Type == 3014 || deployable.Type == 3030 || deployable.Type == 3470 || deployable.Type == 3479 || deployable.Type == 3480 || deployable.Type == 3055 || deployable.Type == 3056)
            {
                // Retail behaviour (2016-11-15 capture, research/captures/2016-11-15/LOCAL_EFFECTS.md): when the
                // "Request Entrance" interaction completes, the server puts status effect 11488 on the nearest
                // shutter door in the player's own LocalEffectsController. The client then plays the door's open
                // animation for that player; the door entity is never removed. The recording alone does not
                // establish how the client doorway collision changes during this scripted passage.
                var openedDoor = DeployableEntity.OpenShutterDoorForCharacter(shard, character, deployable.Position);
                if (openedDoor != null && character.Player is INetworkPlayer passagePlayer && shard.EncounterMan != null
                    && !shard.Encounters.Values.OfType<global::GameServer.Systems.Encounters.Encounters.ShutterDoorPassage>().Any(p => p.IsActiveFor(character)))
                {
                    var passageGuid = shard.GetNextGuid((byte)AeroMessages.Common.Controller.Encounter);
                    shard.EncounterMan.Add(passageGuid, new global::GameServer.Systems.Encounters.Encounters.ShutterDoorPassage(shard, passageGuid, passagePlayer, openedDoor));
                }

                if (openedDoor != null && character.Player is INetworkPlayer netPlayerDoor)
                {
                    shard.Missions?.HandleClientUIEvent(netPlayerDoor, "interact");
                    shard.Missions?.HandleClientUIEvent(netPlayerDoor, "terminal_interact");
                    shard.Missions?.HandleClientUIEvent(netPlayerDoor, "shutter_door");
                    shard.Missions?.HandleClientUIEvent(netPlayerDoor, "authorize");
                    shard.Missions?.HandleClientUIEvent(netPlayerDoor, "door_opened");
                }
            }
        }
    }

    /// <summary>
    /// Launches a character vertically into glider flight with authentic impulse and permissions.
    /// </summary>
    public static void LaunchGlider(IShard shard, INetworkPlayer player, CharacterEntity character)
    {
        if (shard == null || player == null || character == null)
        {
            return;
        }

        character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider, true);
        character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider_hud, true);
        character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.movement, true);
        character.SetGliderProfileId(4);
        character.GliderActivationTime = shard.CurrentTimeLong;
        character.IsAirborne = true;
        character.IsInForcedMovement = true;

        var launchVelocity = new System.Numerics.Vector3(character.Velocity.X, character.Velocity.Y, 45.0f);
        character.Velocity = launchVelocity;

        shard.Physics?.UpdateEntity(character);
        shard.EntityMan?.FlushChanges(character);

        uint clientTime = (uint)character.MovementShortTime;
        if (clientTime == 0 && player.RequestedClientTime > 0)
        {
            clientTime = (uint)player.RequestedClientTime;
        }
        if (clientTime == 0)
        {
            clientTime = shard.CurrentTime;
        }

        var forcedMove = new ForcedMovement
        {
            Data = new AeroMessages.GSS.ForcedMovementData
            {
                Type = 1,
                Unk1 = 0,
                HaveUnk2 = 0,
                Params1 = new AeroMessages.GSS.ForcedMovementType1Params
                {
                    Position = character.Position,
                    Direction = character.AimDirection != System.Numerics.Vector3.Zero ? character.AimDirection : System.Numerics.Vector3.UnitY,
                    Velocity = launchVelocity,
                    Time = clientTime + 1
                }
            },
            ShortTime = shard.CurrentShortTime
        };

        player.NetChannels?[ChannelType.ReliableGss]?.SendMessage(forcedMove, character.EntityId);
        if (character.Character_CombatController != null)
        {
            player.NetChannels?[ChannelType.ReliableGss]?.SendChanges(character.Character_CombatController, character.EntityId);
        }

        shard.Logger?.Information("LaunchGlider: Launched player {PlayerId} into glider flight (Vz=45m/s)", player.PlayerId);
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0071): starts the glider ring course associated with this pad,
    /// if one is defined and the player is on the mission that needs it. Idempotent - re-touching
    /// the pad while a course is already running does not spawn a second set of rings.
    /// </summary>
    public static void StartGliderRingCourse(IShard shard, INetworkPlayer player, System.Numerics.Vector3 padPosition)
    {
        if (shard?.EncounterMan == null || player?.CharacterEntity == null)
        {
            return;
        }

        var course = GliderRingCourseDef.FindForPad(shard.ZoneId, padPosition);
        if (course == null)
        {
            return;
        }

        var missionState = shard.Missions?.GetPlayerMission(player.PlayerId, course.MissionId);
        if (missionState == null || missionState.Status != 2)
        {
            return;
        }

        foreach (var existing in shard.Encounters.Values)
        {
            if (existing is GliderRingCourse running
                && !running.Finished
                && running.Def.MissionId == course.MissionId
                && running.Participants.Contains(player))
            {
                return;
            }
        }

        var guid = shard.GetNextGuid((byte)AeroMessages.Common.Controller.Encounter);
        shard.EncounterMan.Add(guid, new GliderRingCourse(shard, guid, player, course));

        shard.Logger?.Information(
            "Started glider ring course for mission {MissionId} ({Rings} rings) for player {PlayerId}",
            course.MissionId,
            course.Rings.Length,
            player.PlayerId);
    }


    /// <summary>
    /// Every "Authorization Terminal" ([E] Request Entrance) in the client SDB shares interact string
    /// 499133 and completion ability 39455 (verified for 3224, 3396, 3397, 3492, 3494). Matching on that
    /// instead of a hardcoded type list makes the Mountain Base / other gated doors open too.
    /// </summary>
    private static bool IsDoorAuthorizationTerminal(uint type)
    {
        var rec = global::GameServer.StaticDB.SDBInterface.GetDeployable(type);
        return rec != null && (rec.InteractString == 499133 || rec.InteractCompletedAbilityid == 39455);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, System.Collections.Concurrent.ConcurrentDictionary<ulong, byte>> StrifebringersPlanted = new();
}

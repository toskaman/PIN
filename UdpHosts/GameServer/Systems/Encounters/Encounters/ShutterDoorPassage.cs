using System;
using System.Collections.Generic;
using System.Numerics;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Systems.Aptitude;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
/// What the retail server did when a player authorized a shutter door ("Request Entrance"), reconstructed from
/// the 2016-11-15 capture (research/captures/2016-11-15/LOCAL_EFFECTS.md, PERMISSIONS.md):
///   t+0.00s  LocalEffectsController {door, effect 11488} - the door opens for this player only (5s);
///            player gets effects 11487 (3850ms, its remove chain signals the encounter) and 9385 (4000ms,
///            applies 394 = movement speed x0) and loses movement / jump / interact / weapon / melee / abilities;
///   t+3.00s  ForcedMovement Type 1 to a point on the far side of the door, facing through it, and the
///            permissions come back.
/// The recording supports the scripted movement and timing, but does not prove the client collision state
/// or the complete movement path. The destination below remains a reconstruction heuristic pending a
/// continuous retail path comparison (research/captures/2016-11-15/DOOR_PATH.md).
/// </summary>
public class ShutterDoorPassage : BaseEncounter
{
    public const uint DoorOpenLocalEffect = 11488;
    public const uint PassageSignalEffect = 11487;
    public const uint PassageRootEffect = 9385;
    private const ulong CarryDelayMs = 3000;
    private const float CarryDistance = 3.5f;

    private static readonly PermissionFlagsData.CharacterPermissionFlags[] _lockedPermissions =
    [
        PermissionFlagsData.CharacterPermissionFlags.movement,
        PermissionFlagsData.CharacterPermissionFlags.jump,
        PermissionFlagsData.CharacterPermissionFlags.interact,
        PermissionFlagsData.CharacterPermissionFlags.weapon,
        PermissionFlagsData.CharacterPermissionFlags.melee,
        PermissionFlagsData.CharacterPermissionFlags.abilities,
    ];

    private readonly CharacterEntity _character;
    private readonly INetworkPlayer _player;
    private readonly uint _zoneId;
    private readonly Dictionary<PermissionFlagsData.CharacterPermissionFlags, ulong> _ownedPermissionWrites = new();
    private readonly ulong _startTime;
    private readonly Vector3 _destination;
    private readonly Vector3 _facing;
    private bool _done;

    public ShutterDoorPassage(IShard shard, ulong entityId, INetworkPlayer player, DeployableEntity door)
        : base(shard, entityId, player)
    {
        _character = player.CharacterEntity;
        _player = player;
        _zoneId = shard.ZoneId;
        _startTime = shard.CurrentTimeLong;

        // Reconstructed far-side destination, not an exact endpoint recovered from the retail recording.
        // Use the door axis that best matches the player's approach, pointing away from them.
        var approach = door.Position - _character.Position;
        approach.Z = 0;
        approach = approach.LengthSquared() > 0.0001f ? Vector3.Normalize(approach) : Vector3.UnitX;
        _facing = DeployableEntity.ResolveDoorwayAxis(door.Orientation, approach);
        _destination = new Vector3(
            door.Position.X + (_facing.X * CarryDistance),
            door.Position.Y + (_facing.Y * CarryDistance),
            Math.Max(_character.Position.Z, door.Position.Z) + 0.3f);

        foreach (var flag in _lockedPermissions)
        {
            var wasEnabled = _character.CurrentPermissions.TryGetValue(flag, out var enabled) && enabled;
            _character.SetPermissionFlag(flag, false);
            if (wasEnabled)
            {
                _ownedPermissionWrites[flag] = _character.GetPermissionWriteVersion(flag);
            }
        }

        foreach (var effect in new[] { PassageSignalEffect, PassageRootEffect })
        {
            shard.Abilities?.DoApplyEffect(effect, _character, new Context(shard, _character) { InitTime = shard.CurrentTime });
        }

        shard.EncounterMan?.StartUpdatingEncounter(this);
        shard.Logger?.Information("ShutterDoorPassage: {CharId} through door {DoorId}, carry to {Dest} in {Delay}ms", _character.EntityId, door.EntityId, _destination, CarryDelayMs);
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (_done)
        {
            return;
        }

        if (_character.IsDeadOrIncapacitated || !Participants.Contains(_player) || !ReferenceEquals(_player.AssignedShard, Shard)
            || !ReferenceEquals(_player.CharacterEntity, _character) || Shard.ZoneId != _zoneId
            || !Shard.Clients.TryGetValue(_player.SocketId, out var connected) || !ReferenceEquals(connected, _player))
        {
            OnFailure();
            return;
        }

        if (currentTime < _startTime + CarryDelayMs)
        {
            return;
        }

        _done = true;
        Shard.EncounterMan?.StopUpdatingEncounter(this);
        if (_character?.Player != null && Shard.Movement != null)
        {
            Shard.Movement.TeleportCharacter(_character.Player, _character, _destination, _facing);
        }

        RestoreOwnedPermissions();

        OnSuccess();
    }

    public bool IsActiveFor(CharacterEntity character) => !_done && ReferenceEquals(_character, character);

    public override void OnFailure()
    {
        if (_done)
        {
            return;
        }

        _done = true;
        Shard.EncounterMan?.StopUpdatingEncounter(this);
        RestoreOwnedPermissions();
        base.OnFailure();
    }

    private void RestoreOwnedPermissions()
    {
        foreach (var (flag, version) in _ownedPermissionWrites)
        {
            // A later permission command owns its restriction, even when it also wrote false.
            if (_character.GetPermissionWriteVersion(flag) == version)
            {
                _character.SetPermissionFlag(flag, true);
            }
        }

        _ownedPermissionWrites.Clear();
    }
}

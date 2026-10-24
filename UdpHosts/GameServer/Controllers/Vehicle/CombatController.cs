using System.Collections.Generic;
using Aero.Protocol;
using AeroMessages.GSS.Vehicle.Command;
using AeroMessages.GSS.Vehicle.Event;
using GameServer.Entities;
using GameServer.Entities.Vehicle;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.Systems.Aptitude;
using Serilog;

namespace GameServer.Controllers.Vehicle;

[Typecode(GssVehicleView.CombatController)]
public class CombatController : Base
{
    private ILogger _logger;

    public override void Init(INetworkClient client, IPlayer player, IShard shard, ILogger logger)
    {
        _logger = logger.ForContext<VehicleEntity>();
    }

    [MessageID(GssVehicleCommand.ActivateAbility)]
    public void ActivateAbility(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var activateAbility = packet.Unpack<ActivateAbility>();

        if (!client.AssignedShard.Entities.TryGetValue(entityId & 0xffffffffffffff00, out var entity) || entity is not VehicleEntity vehicle)
        {
            return;
        }

        var character = player.CharacterEntity;
        if (character == null || !character.CanDriveVehicle)
        {
            return;
        }

        if (vehicle.ControllingPlayer != player && !vehicle.IsEntitySeated(character))
        {
            return;
        }

        if (!vehicle.Alive)
        {
            return;
        }

        if (!vehicle.Abilities.TryGetValue((byte)activateAbility.AbilitySlotIndex, out var abilityId) || abilityId == 0)
        {
            return;
        }

        var shard = character.Shard;

        if (character.IsPlayerControlled)
        {
            var message = new AbilityActivated() { AbilityId = abilityId, Time = activateAbility.Time };

            character.Player.NetChannels[ChannelType.ReliableGss].SendMessage(message, character.EntityId);
        }

        shard.Abilities.HandleActivateAbility(shard, vehicle, abilityId, activateAbility.Time, new AptitudeTargets(vehicle));
    }

    [MessageID(GssVehicleCommand.DeactivateAbility)]
    public void DeactivateAbility(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var deactivateAbility = packet.Unpack<DeactivateAbility>();
        client.AssignedShard.Entities.TryGetValue(entityId & 0xffffffffffffff00, out IEntity entity);
        if (entity is not VehicleEntity vehicle)
        {
            return;
        }

        var character = player.CharacterEntity;
        if (character == null || !character.CanDriveVehicle)
        {
            return;
        }

        var abilityId = vehicle.Abilities.GetValueOrDefault((byte)deactivateAbility.AbilitySlotIndex);
        if (abilityId != 0)
        {
            client.AssignedShard.Abilities.HandleDeactivateAbility(client.AssignedShard, vehicle, abilityId);
        }
    }
}
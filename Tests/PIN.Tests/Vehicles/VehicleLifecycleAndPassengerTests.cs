using System.Numerics;
using AeroMessages.GSS.Vehicle.Command;
using GameServer.Entities.Character;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Vehicles;

public class VehicleLifecycleAndPassengerTests
{
    [Fact]
    public void Vehicle_Initialization_And_SeatConfiguration()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50001);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 101,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            DriverPosture = 1,
            DriverPoseFile = 1234,
            MaxPassengers = 2,
            HasActivePassenger = true,
            PassengerPosture = 2,
            PasengerPoseFile = 5678,
            FactionId = 1,
        };

        vehicle.Load(vehicleInfo);

        Assert.True(vehicle.Alive);
        Assert.Equal(5000u, vehicle.CurrentHealth);
        Assert.Equal(5000u, vehicle.MaxHealth);
        Assert.Equal(AttachmentRole.Driver, vehicle.Occupants[0].Role);
        Assert.Equal(AttachmentRole.ActivePassenger, vehicle.Occupants[1].Role);
        Assert.Equal(AttachmentRole.ActivePassenger, vehicle.Occupants[2].Role);
        Assert.Equal(3, vehicle.GetNumberOfFreeSeats());
        Assert.False(vehicle.IsPlayerControlled);
    }

    [Fact]
    public void Vehicle_MultiPassenger_AddAndRemove_TracksRolesAndControllingPlayer()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50002);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 102,
            MaxHitPoints = 4000,
            HasDriverSeat = true,
            MaxPassengers = 1,
            HasActivePassenger = false,
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 1001)
        {
            Player = driverPlayer,
            Position = new Vector3(10, 20, 30),
        };
        driverPlayer.CharacterEntity = driverChar;

        var passengerPlayer = new TestPlayer(shard);
        var passengerChar = new CharacterEntity(shard, 1002)
        {
            Player = passengerPlayer,
            Position = new Vector3(10, 20, 30),
        };
        passengerPlayer.CharacterEntity = passengerChar;

        // Add driver
        vehicle.AddOccupant(driverChar);
        Assert.True(vehicle.IsPlayerControlled);
        Assert.Equal(driverPlayer, vehicle.ControllingPlayer);
        Assert.True(vehicle.IsEntitySeated(driverChar));
        Assert.Equal(1, vehicle.GetNumberOfFreeSeats());

        // Add passenger
        vehicle.AddOccupant(passengerChar);
        Assert.True(vehicle.IsEntitySeated(passengerChar));
        Assert.Equal(0, vehicle.GetNumberOfFreeSeats());

        // Remove passenger
        vehicle.RemoveOccupant(passengerChar);
        Assert.False(vehicle.IsEntitySeated(passengerChar));
        Assert.Equal(1, vehicle.GetNumberOfFreeSeats());
        Assert.True(vehicle.IsPlayerControlled);

        // Remove driver
        vehicle.RemoveOccupant(driverChar);
        Assert.False(vehicle.IsEntitySeated(driverChar));
        Assert.Null(vehicle.ControllingPlayer);
        Assert.False(vehicle.IsPlayerControlled);
        Assert.Equal(2, vehicle.GetNumberOfFreeSeats());
    }

    [Fact]
    public void Vehicle_MovementRelay_SynchronizesPassengerPositions()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50003);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 103,
            MaxHitPoints = 3000,
            HasDriverSeat = true,
            MaxPassengers = 2,
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 2001)
        {
            Player = driverPlayer,
            Position = new Vector3(0, 0, 0),
        };
        driverPlayer.CharacterEntity = driverChar;

        var passengerPlayer = new TestPlayer(shard);
        var passengerChar = new CharacterEntity(shard, 2002)
        {
            Player = passengerPlayer,
            Position = new Vector3(0, 0, 0),
        };
        passengerPlayer.CharacterEntity = passengerChar;

        vehicle.AddOccupant(driverChar);
        vehicle.AddOccupant(passengerChar);

        var client = new TestNetworkClient(shard);
        var newPosition = new Vector3(500, 600, 700);
        var newRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.25f);

        shard.Movement.VehicleMovementInput(client, vehicle, new MovementInput
        {
            Position = newPosition,
            Rotation = newRotation,
            Direction = Vector3.UnitX,
            MovementState = 0x8000,
            Time = 12345,
        });

        // Vehicle, driver, and passenger must all share the updated world position and orientation
        Assert.Equal(newPosition, vehicle.Position);
        Assert.Equal(newPosition, driverChar.Position);
        Assert.Equal(newPosition, passengerChar.Position);
        Assert.Equal(newRotation, vehicle.Orientation);
        Assert.Equal(newRotation, driverChar.Orientation);
        Assert.Equal(newRotation, passengerChar.Orientation);
        Assert.Equal(unchecked((short)0xd000), passengerChar.MovementState);
        Assert.NotEmpty(passengerPlayer.SequencedMessages);
    }

    [Fact]
    public void Vehicle_DamageAndShields_MitigationAndHealthUpdates()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50004);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 104,
            MaxHitPoints = 2000,
            HasDriverSeat = true,
        };
        vehicle.Load(vehicleInfo);

        vehicle.SetCurrentShields(400);

        // 1. Partial shield absorption (250 dmg against 400 shield -> 150 shield left, 2000 hp)
        shard.Damage.ApplyDamage(vehicle, 250);
        Assert.Equal(150u, vehicle.CurrentShields);
        Assert.Equal(2000u, vehicle.CurrentHealth);
        Assert.Equal(2000u, vehicle.Vehicle_ObserverView.CurrentHealthProp);

        // 2. Shield break + health damage (450 dmg against 150 shield -> 0 shield, 1700 hp)
        shard.Damage.ApplyDamage(vehicle, 450);
        Assert.Equal(0u, vehicle.CurrentShields);
        Assert.Equal(1700u, vehicle.CurrentHealth);
        Assert.Equal(1700u, vehicle.Vehicle_ObserverView.CurrentHealthProp);

        // 3. Vehicle heal (500 heal -> 2000 hp, clamped at MaxHitPoints)
        shard.Damage.ApplyHeal(vehicle, 500);
        Assert.Equal(2000u, vehicle.CurrentHealth);
    }

    [Fact]
    public void Vehicle_FatalDamage_EjectsAllOccupantsAndMarksDead()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50005);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 105,
            MaxHitPoints = 1000,
            HasDriverSeat = true,
            MaxPassengers = 1,
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 3001)
        {
            Player = driverPlayer,
        };
        driverPlayer.CharacterEntity = driverChar;

        var passengerPlayer = new TestPlayer(shard);
        var passengerChar = new CharacterEntity(shard, 3002)
        {
            Player = passengerPlayer,
        };
        passengerPlayer.CharacterEntity = passengerChar;

        vehicle.AddOccupant(driverChar);
        vehicle.AddOccupant(passengerChar);

        Assert.True(driverChar.IsAttached);
        Assert.True(passengerChar.IsAttached);

        // Deal fatal damage to vehicle
        shard.Damage.ApplyDamage(vehicle, 5000);

        Assert.False(vehicle.Alive);
        Assert.Equal(0u, vehicle.CurrentHealth);
        Assert.False(driverChar.IsAttached);
        Assert.False(passengerChar.IsAttached);
        Assert.Null(vehicle.ControllingPlayer);
        Assert.False(vehicle.IsPlayerControlled);
        Assert.Equal(2, vehicle.GetNumberOfFreeSeats());
    }

    [Fact]
    public void Vehicle_DriverDeath_DismountsImmediatelyAndClearsControllingPlayer()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50006);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 106,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            MaxPassengers = 1,
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 4001)
        {
            Player = driverPlayer,
            Alive = true,
        };
        driverPlayer.CharacterEntity = driverChar;
        shard.Entities[driverChar.EntityId] = driverChar;
        shard.Entities[vehicle.EntityId] = vehicle;
        shard.CharacterLifecycle.OnCharacterCreated(driverChar);

        vehicle.AddOccupant(driverChar);
        Assert.True(driverChar.IsAttached);
        Assert.Equal(driverPlayer, vehicle.ControllingPlayer);
        Assert.True(vehicle.IsPlayerControlled);
        Assert.Equal(1, vehicle.GetNumberOfFreeSeats());

        // Driver dies
        shard.CharacterLifecycle.ForceDeath(driverChar);

        // Driver must be dismounted immediately
        Assert.False(driverChar.IsAttached);
        Assert.Null(driverChar.AttachedToEntity);
        Assert.Null(vehicle.ControllingPlayer);
        Assert.False(vehicle.IsPlayerControlled);
        Assert.False(vehicle.IsEntitySeated(driverChar));
        Assert.Equal(2, vehicle.GetNumberOfFreeSeats());
    }

    [Fact]
    public void Vehicle_DeadDriver_MovementInputIgnored()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50007)
        {
            Position = new Vector3(100, 200, 300),
        };

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 107,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            MaxPassengers = 0,
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 4002)
        {
            Player = driverPlayer,
            Alive = true,
            Position = new Vector3(100, 200, 300),
        };
        driverPlayer.CharacterEntity = driverChar;
        shard.Entities[driverChar.EntityId] = driverChar;
        shard.Entities[vehicle.EntityId] = vehicle;
        shard.CharacterLifecycle.OnCharacterCreated(driverChar);

        vehicle.AddOccupant(driverChar);

        // Kill driver
        shard.CharacterLifecycle.ForceDeath(driverChar);

        // Attempt movement input while dead
        var client = new TestNetworkClient(shard);
        shard.Movement.VehicleMovementInput(client, vehicle, new MovementInput
        {
            Position = new Vector3(999, 999, 999),
            Rotation = Quaternion.Identity,
            Direction = Vector3.UnitX,
            MovementState = 0x8000,
            Time = 99999,
        });

        // Vehicle must NOT have moved
        Assert.Equal(new Vector3(100, 200, 300), vehicle.Position);
    }

    [Fact]
    public void Vehicle_DeadCharacter_CannotInteractOrMount()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50008);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 108,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            MaxPassengers = 1,
        };
        vehicle.Load(vehicleInfo);

        var deadPlayer = new TestPlayer(shard);
        var deadChar = new CharacterEntity(shard, 4003)
        {
            Player = deadPlayer,
            Alive = false,
        };
        deadChar.SetCharacterState(AeroMessages.GSS.Character.CharacterStateData.CharacterStatus.Dead, 0);

        Assert.False(vehicle.CanBeInteractedBy(deadChar));

        // Direct mount attempt must also be rejected
        vehicle.AddOccupant(deadChar);
        Assert.False(vehicle.IsEntitySeated(deadChar));
        Assert.Null(vehicle.ControllingPlayer);
        Assert.Equal(2, vehicle.GetNumberOfFreeSeats());
    }
}

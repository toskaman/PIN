using System;
using System.Collections.Generic;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Turret.Command;
using GameServer.Controllers.Turret;
using GameServer.Entities.Character;
using GameServer.Entities.Vehicle;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.vcs;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Vehicles;

public class VehicleTurretCombatTests
{
    [Fact]
    public void Vehicle_WithTurrets_SpawnsAndConfiguresTurretEntities()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60001);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 150,
            MaxHitPoints = 6000,
            HasDriverSeat = true,
            DriverPosture = 1,
            DriverPoseFile = 1234,
            MaxPassengers = 1,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5,
                    GunnerPoseFileOffset = new FauFau.Util.CommmonDataTypes.Vector3 { x = 0, y = 0, z = 1 }
                }
            ]
        };

        vehicle.Load(vehicleInfo);

        Assert.Single(vehicle.Turrets);
        var turret = vehicle.Turrets[0];
        Assert.Equal(132u, turret.Type);
        Assert.Equal(vehicle, turret.Parent);
        Assert.Equal(vehicle.Position, turret.Position);
        Assert.Equal(AttachmentRole.Driver, vehicle.Occupants[0].Role);
        Assert.Equal(AttachmentRole.Turret, vehicle.Occupants[1].Role);
        Assert.Equal(0, vehicle.Occupants[1].TurretIndex);
        Assert.False(turret.IsPlayerControlled);
    }

    [Fact]
    public void MountTurretSeat_SetsControllingPlayer_AndAttachesCharacter()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60002);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 151,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            MaxPassengers = 0,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5
                }
            ]
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 2001)
        {
            Player = driverPlayer,
            Position = new Vector3(0, 0, 0)
        };
        driverPlayer.CharacterEntity = driverChar;

        var gunnerPlayer = new TestPlayer(shard);
        var gunnerChar = new CharacterEntity(shard, 2002)
        {
            Player = gunnerPlayer,
            Position = new Vector3(0, 0, 0)
        };
        gunnerPlayer.CharacterEntity = gunnerChar;

        // Driver takes seat 0
        vehicle.AddOccupant(driverChar);
        Assert.Equal(driverPlayer, vehicle.ControllingPlayer);

        // Gunner takes seat 1 (Turret seat)
        vehicle.AddOccupant(gunnerChar);

        var turret = vehicle.Turrets[0];
        Assert.True(turret.IsPlayerControlled);
        Assert.Equal(gunnerPlayer, turret.ControllingPlayer);
        Assert.NotNull(gunnerChar.AttachedTo);
        Assert.Equal(AttachedToData.AttachmentRoleType.Turret, gunnerChar.AttachedTo.Value.Role);
        Assert.Equal(turret, gunnerChar.AttachedToEntity);
    }

    [Fact]
    public void Turret_PoseUpdate_ReplicatesRotationAndComputesAimDirection()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60003);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 152,
            MaxHitPoints = 5000,
            HasDriverSeat = false,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5
                }
            ]
        };
        vehicle.Load(vehicleInfo);

        var gunnerPlayer = new TestPlayer(shard);
        var gunnerChar = new CharacterEntity(shard, 2003)
        {
            Player = gunnerPlayer,
            Position = new Vector3(0, 0, 0)
        };
        gunnerPlayer.CharacterEntity = gunnerChar;

        vehicle.AddOccupant(gunnerChar);
        var turret = vehicle.Turrets[0];

        // 90 degree clockwise rotation around Z axis (facing +X)
        var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2f);
        turret.SetAimPose(rot);

        Assert.Equal(rot, turret.Orientation);

        // Aim direction should point along +X
        Assert.True(turret.AimDirection.X > 0.9f);
        Assert.True(MathF.Abs(turret.AimDirection.Y) < 0.1f);
    }

    [Fact]
    public void Turret_FireBurstAndFireEnd_UpdatesObserverViewProps()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60004);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 153,
            MaxHitPoints = 5000,
            HasDriverSeat = false,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5
                }
            ]
        };
        vehicle.Load(vehicleInfo);

        var turret = vehicle.Turrets[0];

        turret.SetFireBurst(50000);
        Assert.Equal(50000u, turret.Turret_ObserverView.WeaponBurstFiredProp);

        turret.SetFireEnd(50150);
        Assert.Equal(50150u, turret.Turret_ObserverView.WeaponBurstEndedProp);
    }

    [Fact]
    public void Turret_FireWeaponProjectile_DealsDamageToHostileTargetInCone()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60005);
        vehicle.Position = new Vector3(0, 0, 0);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 154,
            MaxHitPoints = 5000,
            HasDriverSeat = false,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5
                }
            ]
        };
        vehicle.Load(vehicleInfo);

        var gunnerPlayer = new TestPlayer(shard);
        var gunnerChar = new CharacterEntity(shard, 2005)
        {
            Player = gunnerPlayer,
            Position = new Vector3(0, 0, 0),
            HostilityInfo = new HostilityInfoData
            {
                Flags = HostilityInfoData.HostilityFlags.Faction,
                FactionId = 1
            }
        };
        gunnerChar.SetMaxHealth(1000, true);
        gunnerPlayer.CharacterEntity = gunnerChar;
        vehicle.AddOccupant(gunnerChar);

        // Hostile enemy target 10m directly in front of the vehicle/turret (+Y axis)
        var enemy = new CharacterEntity(shard, 2006)
        {
            Position = new Vector3(0, 10, 0),
            HostilityInfo = new HostilityInfoData
            {
                Flags = HostilityInfoData.HostilityFlags.Faction,
                FactionId = 2
            }
        };
        enemy.SetMaxHealth(500, true);
        shard.Entities[enemy.EntityId] = enemy;

        var turret = vehicle.Turrets[0];
        turret.Position = vehicle.Position;

        // Gunner fires straight ahead (+Y)
        turret.FireProjectile(60000, new Vector3(0, 1, 0));

        Assert.Equal(60000u, turret.Turret_ObserverView.WeaponBurstFiredProp);
        Assert.True(enemy.CurrentHealth < 500, "Enemy target should have taken damage from turret fire.");
    }

    [Fact]
    public void DismountTurretSeat_ClearsControllingPlayer_AndDetachesCharacter()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60006);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 155,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5
                }
            ]
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 20070)
        {
            Player = driverPlayer,
            Position = new Vector3(0, 0, 0)
        };
        driverPlayer.CharacterEntity = driverChar;
        vehicle.AddOccupant(driverChar);

        var gunnerPlayer = new TestPlayer(shard);
        var gunnerChar = new CharacterEntity(shard, 2007)
        {
            Player = gunnerPlayer,
            Position = new Vector3(0, 0, 0)
        };
        gunnerPlayer.CharacterEntity = gunnerChar;

        vehicle.AddOccupant(gunnerChar);
        var turret = vehicle.Turrets[0];
        Assert.True(turret.IsPlayerControlled);

        // Gunner dismounts
        vehicle.RemoveOccupant(gunnerChar);

        Assert.False(turret.IsPlayerControlled);
        Assert.Null(turret.ControllingPlayer);
        Assert.Null(gunnerChar.AttachedTo);
        Assert.Null(vehicle.Occupants[1].Occupant);
    }

    [Fact]
    public void VehicleMovement_SynchronizesAllTurretPositions()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60007);
        vehicle.Position = new Vector3(10, 20, 30);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 156,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5
                }
            ]
        };
        vehicle.Load(vehicleInfo);

        var turret = vehicle.Turrets[0];
        Assert.Equal(new Vector3(10, 20, 30), turret.Position);

        // Vehicle moves to new location
        vehicle.SetPosition(new Vector3(150, 250, 350));
        Assert.Equal(new Vector3(150, 250, 350), turret.Position);
    }

    [Fact]
    public void EjectAllOccupants_DetachesBothDriverAndTurretGunner()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 60008);

        var vehicleInfo = new VehicleInfoResult
        {
            VehicleId = 157,
            MaxHitPoints = 5000,
            HasDriverSeat = true,
            Turrets =
            [
                new TurretComponentDef
                {
                    TurretType = 132,
                    GunnerPoseFile = 189601,
                    Posture = 5
                }
            ]
        };
        vehicle.Load(vehicleInfo);

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 2008)
        {
            Player = driverPlayer,
            Position = new Vector3(0, 0, 0)
        };
        driverPlayer.CharacterEntity = driverChar;

        var gunnerPlayer = new TestPlayer(shard);
        var gunnerChar = new CharacterEntity(shard, 2009)
        {
            Player = gunnerPlayer,
            Position = new Vector3(0, 0, 0)
        };
        gunnerPlayer.CharacterEntity = gunnerChar;

        vehicle.AddOccupant(driverChar);
        vehicle.AddOccupant(gunnerChar);

        Assert.True(vehicle.IsPlayerControlled);
        Assert.True(vehicle.Turrets[0].IsPlayerControlled);

        vehicle.EjectAllOccupants();

        Assert.False(vehicle.IsPlayerControlled);
        Assert.Null(vehicle.ControllingPlayer);
        Assert.False(vehicle.Turrets[0].IsPlayerControlled);
        Assert.Null(vehicle.Turrets[0].ControllingPlayer);
        Assert.Null(driverChar.AttachedTo);
        Assert.Null(gunnerChar.AttachedTo);
    }
}

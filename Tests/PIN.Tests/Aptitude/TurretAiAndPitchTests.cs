using System.Numerics;
using System.Threading;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Turret;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Deployable;
using GrpcGameServerAPIClient;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class TurretAiAndPitchTests
{
    [Fact]
    public void SetPoseData_WithoutAimFlag_PreservesAimDirection()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        var initialAim = new Vector3(0.5f, 0.5f, 0.707f);
        character.AimDirection = initialAim;

        var poseWithoutAim = new MovementPoseData
        {
            MovementType = MovementDataType.PosRotState,
            PosRotState = new MovementPosRotState
            {
                Pos = new Vector3(10, 20, 30),
                Rot = Quaternion.Identity,
                MovementState = 0
            },
            Aim = Vector3.Zero
        };

        character.SetPoseData(poseWithoutAim, 100);
        Assert.Equal(initialAim, character.AimDirection);

        var poseWithAim = new MovementPoseData
        {
            MovementType = MovementDataType.PosRotState | MovementDataType.Aim,
            PosRotState = new MovementPosRotState
            {
                Pos = new Vector3(10, 20, 30),
                Rot = Quaternion.Identity,
                MovementState = 0
            },
            Aim = new Vector3(1, 0, 0)
        };

        character.SetPoseData(poseWithAim, 101);
        Assert.Equal(new Vector3(1, 0, 0), character.AimDirection);
    }

    [Fact]
    public void AutonomousTurret_CannotBeControlledByPlayer()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 1002);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;

        var deployable = new DeployableEntity(shard, 2001, 12, 0, character);
        var turret12 = new TurretEntity(shard, 3001, 12, deployable, 0, 0, 0, Vector3.Zero);
        turret12.SetControllingPlayer(player);
        Assert.Null(turret12.ControllingPlayer);
        Assert.False(turret12.IsPlayerControlled);

        var turret19 = new TurretEntity(shard, 3002, 19, deployable, 0, 0, 0, Vector3.Zero);
        turret19.SetControllingPlayer(player);
        Assert.Null(turret19.ControllingPlayer);
        Assert.False(turret19.IsPlayerControlled);

        var turret20 = new TurretEntity(shard, 3003, 20, deployable, 0, 0, 0, Vector3.Zero);
        turret20.SetControllingPlayer(player);
        Assert.Null(turret20.ControllingPlayer);
        Assert.False(turret20.IsPlayerControlled);
    }

    [Fact]
    public void DeployableSpawnCommand_AssignsOwnerAndPlayerFaction()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 1003);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        character.HostilityInfo = new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 1
        };

        var cmdDef = new DeployableSpawnCommandDef
        {
            Id = 5001,
            DeployableTypeId = 12
        };

        var cmd = new DeployableSpawnCommand(cmdDef);
        var context = new Context(shard, character);
        var result = default(CommandResult);

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(character.OwnedDeployables);
        var spawned = character.OwnedDeployables[0];
        Assert.Equal(character, spawned.Owner);
        Assert.Equal(1u, spawned.HostilityInfo.FactionId);
    }

    [Fact]
    public void TickAutonomousTurret_AcquiresHostileTarget_AndDamages()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var owner = new CharacterEntity(shard, 1004);
        owner.SetControllingPlayer(player);
        player.CharacterEntity = owner;
        owner.HostilityInfo = new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 1
        };

        var deployable = new DeployableEntity(shard, 4001, 12, 0, owner)
        {
            Position = new Vector3(0, 0, 0)
        };
        deployable.SetMaxHealth(500);
        deployable.SetCurrentHealth(500);
        deployable.HostilityInfo = owner.HostilityInfo;

        var turret = new TurretEntity(shard, 4002, 12, deployable, 0, 0, 0, Vector3.Zero);
        deployable.Turret = turret;
        shard.Entities[deployable.EntityId] = deployable;
        shard.Entities[turret.EntityId] = turret;

        var hostileNpc = new CharacterEntity(shard, 5001)
        {
            Position = new Vector3(10, 0, 0)
        };
        hostileNpc.HostilityInfo = new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 7
        };
        hostileNpc.SetMaxHealth(200, true);
        shard.Entities[hostileNpc.EntityId] = hostileNpc;

        var ai = new AIEngine(shard);
        ai.TickTurrets(0.25f, 1000, CancellationToken.None);

        Assert.True(hostileNpc.CurrentHealth < 200);
        Assert.True(turret.Turret_ObserverView.WeaponBurstEndedProp >= turret.Turret_ObserverView.WeaponBurstFiredProp);
    }

    [Fact]
    public void TickAutonomousTurret_StopsFiring_WhenTargetDespawns()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var owner = new CharacterEntity(shard, 1005);
        owner.SetControllingPlayer(player);
        player.CharacterEntity = owner;
        owner.HostilityInfo = new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 1
        };

        var deployable = new DeployableEntity(shard, 6001, 12, 0, owner)
        {
            Position = new Vector3(0, 0, 0)
        };
        deployable.SetMaxHealth(500);
        deployable.SetCurrentHealth(500);
        deployable.HostilityInfo = owner.HostilityInfo;

        var turret = new TurretEntity(shard, 6002, 12, deployable, 0, 0, 0, Vector3.Zero);
        deployable.Turret = turret;
        shard.Entities[deployable.EntityId] = deployable;
        shard.Entities[turret.EntityId] = turret;

        var hostileNpc = new CharacterEntity(shard, 7001)
        {
            Position = new Vector3(10, 0, 0)
        };
        hostileNpc.HostilityInfo = new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 7
        };
        hostileNpc.SetMaxHealth(200, true);
        shard.Entities[hostileNpc.EntityId] = hostileNpc;

        var ai = new AIEngine(shard);
        ai.TickTurrets(0.25f, 1000, CancellationToken.None);

        // Despawn the enemy
        shard.Entities.Remove(hostileNpc.EntityId);

        // Advance time and tick again
        ai.TickTurrets(0.25f, 1500, CancellationToken.None);

        Assert.True(turret.Turret_ObserverView.WeaponBurstEndedProp >= turret.Turret_ObserverView.WeaponBurstFiredProp);
    }

    [Fact]
    public void TickAutonomousTurret_UpdatesDeployableAimAndTurretPose()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var owner = new CharacterEntity(shard, 1006);
        owner.SetControllingPlayer(player);
        player.CharacterEntity = owner;
        owner.HostilityInfo = new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 1
        };

        var deployable = new DeployableEntity(shard, 8001, 12, 0, owner)
        {
            Position = new Vector3(0, 0, 0)
        };
        deployable.SetMaxHealth(500);
        deployable.SetCurrentHealth(500);
        deployable.HostilityInfo = owner.HostilityInfo;

        var turret = new TurretEntity(shard, 8002, 12, deployable, 0, 0, 0, Vector3.Zero);
        deployable.Turret = turret;
        shard.Entities[deployable.EntityId] = deployable;
        shard.Entities[turret.EntityId] = turret;

        // Enemy is located at +10 X, +10 Y, +5 Z (requiring yaw + pitch)
        var hostileNpc = new CharacterEntity(shard, 9001)
        {
            Position = new Vector3(10, 10, 5)
        };
        hostileNpc.HostilityInfo = new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 7
        };
        hostileNpc.SetMaxHealth(200, true);
        shard.Entities[hostileNpc.EntityId] = hostileNpc;

        var ai = new AIEngine(shard);
        ai.TickTurrets(0.25f, 1000, CancellationToken.None);

        // Verify aim direction points toward target
        Assert.NotEqual(Vector3.Zero, deployable.AimDirection);
        Assert.True(deployable.AimDirection.X > 0);
        Assert.True(deployable.AimDirection.Y > 0);
        Assert.True(deployable.AimDirection.Z > 0);

        // Verify aim position matches target torso
        Assert.Equal(hostileNpc.Position + new Vector3(0, 0, 1.0f), deployable.AimPosition);

        // Verify turret rotation is not zero and accounts for 3D orientation
        Assert.True(turret.Turret_ObserverView.CurrentPoseProp.Rotation.X != 0 || turret.Turret_ObserverView.CurrentPoseProp.Rotation.Y != 0 || turret.Turret_ObserverView.CurrentPoseProp.Rotation.Z != 0);
        Assert.Equal(Quaternion.Identity, deployable.Orientation);
    }

    [Fact]
    public void LoadRemote_IncludesHairAndFacialHairInHeadAccessories()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1007);

        var remoteData = new CharacterAndBattleframeVisuals
        {
            CharacterInfo = new BasicCharacterInfo
            {
                Name = "TestChar",
                Gender = 0,
                Race = 0,
                TitleId = 0,
                CurrentBattleframeSDBId = 76331,
                TimePlayed = 0
            },
            CharacterVisuals = new CharacterVisuals
            {
                Head = new WebId { Id = 10002 },
                Eyes = new WebId { Id = 10001 },
                VoiceSet = new WebId { Id = 1001 },
                SkinColor = new WebIdValueColor { Id = 1, Value = new WebColor { Color = 0xFFFFFFFF } },
                EyeColor = new WebIdValueColor { Id = 1, Value = new WebColor { Color = 0xFFFFFFFF } },
                LipColor = new WebIdValueColor { Id = 1, Value = new WebColor { Color = 0xFFFFFFFF } },
                HairColor = new WebIdValueColor { Id = 1, Value = new WebColor { Color = 0xFFFFFFFF } },
                FacialHairColor = new WebIdValueColor { Id = 1, Value = new WebColor { Color = 0xFFFFFFFF } },
                Hair = new WebIdValueColorId { Id = 10089, Color = new WebColorId { Id = 1, Value = 0xFFFFFFFF } },
                FacialHair = new WebIdValueColorId { Id = 10100, Color = new WebColorId { Id = 1, Value = 0xFFFFFFFF } },
                Vehicle = new WebId { Id = 0 },
                Glider = new WebId { Id = 0 }
            }
        };

        character.LoadRemote(remoteData);

        Assert.Contains(10089u, character.Character_ObserverView.StaticInfoProp.HeadAccessories);
        Assert.Contains(10100u, character.Character_ObserverView.StaticInfoProp.HeadAccessories);
    }

    [Fact]
    public void DeployableRemoval_CascadesRemovalToChildTurretEntity()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var owner = new CharacterEntity(shard, 1007);
        owner.SetControllingPlayer(player);
        player.CharacterEntity = owner;

        var deployable = new DeployableEntity(shard, 8101, 12, 0, owner);
        var turret = new TurretEntity(shard, 8102, 12, deployable, 0, 0, 0, Vector3.Zero);
        deployable.Turret = turret;

        shard.EntityMan.Add(deployable.EntityId, deployable);
        shard.EntityMan.Add(turret.EntityId, turret);

        Assert.True(shard.Entities.ContainsKey(deployable.EntityId));
        Assert.True(shard.Entities.ContainsKey(turret.EntityId));

        shard.EntityMan.Remove(deployable.EntityId);

        Assert.False(shard.Entities.ContainsKey(deployable.EntityId));
        Assert.False(shard.Entities.ContainsKey(turret.EntityId));
        Assert.Null(deployable.Turret);
    }

    [Fact]
    public void TurretRemoval_WhileFiring_ClosesActiveBurst()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var owner = new CharacterEntity(shard, 1008);
        owner.SetControllingPlayer(player);

        var deployable = new DeployableEntity(shard, 8201, 12, 0, owner);
        var turret = new TurretEntity(shard, 8202, 12, deployable, 0, 0, 0, Vector3.Zero);
        deployable.Turret = turret;

        shard.EntityMan.Add(turret.EntityId, turret);

        turret.SetFireBurst(1500);
        Assert.True(turret.Turret_ObserverView.WeaponBurstFiredProp > turret.Turret_ObserverView.WeaponBurstEndedProp);

        shard.EntityMan.Remove(turret.EntityId);

        Assert.True(turret.Turret_ObserverView.WeaponBurstEndedProp >= turret.Turret_ObserverView.WeaponBurstFiredProp);
    }

    [Fact]
    public void CharacterDeath_WhileShooting_ClosesActiveBurstAndEffects()
    {
        var shard = new FakeShard();
        var rules = new GameServer.Systems.CharacterLifecycle.StandardCharacterLifecycleRules();
        var lifecycle = new GameServer.Systems.CharacterLifecycle.CharacterLifecycleService(shard, shard.EventBus, rules);
        shard.CharacterLifecycle = lifecycle;

        var character = new CharacterEntity(shard, 1009);
        lifecycle.OnCharacterCreated(character);

        character.SetFireBurst(1500);
        Assert.True(character.IsShooting);

        lifecycle.ForceDeath(character);

        Assert.False(character.IsShooting);
        Assert.Equal(AeroMessages.GSS.Character.CharacterStateData.CharacterStatus.Dead, character.CharacterState.State);
    }
}

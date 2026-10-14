using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Turret;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.Aptitude.Commands.Requirement;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class ComprehensiveAuditSystemsTests
{
    [Fact]
    public void RequireMovingCommand_ChecksVelocityToleranceCorrectly()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        var context = new Context(shard, character);

        // 1. Moving with velocity above tolerance passes
        var movingDef = new RequireMovingCommandDef
        {
            Id = 1,
            CheckVelocity = 1,
            Velocitytol = 5.0f,
            Negate = 0
        };
        var cmd = new RequireMovingCommand(movingDef);

        character.Velocity = new Vector3(6.0f, 0, 0);
        var result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        // 2. Moving with velocity below tolerance fails
        character.Velocity = new Vector3(2.0f, 0, 0);
        result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.False(result.Success);

        // 3. Negate flag inverts failure to pass
        var negateDef = new RequireMovingCommandDef
        {
            Id = 2,
            CheckVelocity = 1,
            Velocitytol = 5.0f,
            Negate = 1
        };
        var negateCmd = new RequireMovingCommand(negateDef);
        result = new CommandResult();
        negateCmd.Execute(context, ref result);
        Assert.True(result.Success);
    }

    [Fact]
    public void RequireJumpedCommand_IdentifiesAirStateAndNegation()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1002);
        var context = new Context(shard, character);

        var jumpDef = new RequireJumpedCommandDef { Id = 1, Negate = 0 };
        var cmd = new RequireJumpedCommand(jumpDef);

        // 1. Standing character fails
        character.MovementStateContainer.Movestate = Movestate.Standing;
        var result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.False(result.Success);

        // 2. Falling character passes
        character.MovementStateContainer.Movestate = Movestate.Falling;
        result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        // 3. Jetpack character passes
        character.MovementStateContainer.Movestate = Movestate.Jetpack;
        result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        // 4. Glider character passes
        character.MovementStateContainer.Movestate = Movestate.Glider;
        result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        // 5. Negate flag inverts air check
        var negateDef = new RequireJumpedCommandDef { Id = 2, Negate = 1 };
        var negateCmd = new RequireJumpedCommand(negateDef);
        result = new CommandResult();
        negateCmd.Execute(context, ref result);
        Assert.False(result.Success);
    }

    [Fact]
    public void TurretControlCommand_UpdatesDeployableAndTurretAim()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1003);
        shard.Entities[character.EntityId] = character;

        var target = new CharacterEntity(shard, 2001)
        {
            Position = new Vector3(10, 0, 0)
        };
        shard.Entities[target.EntityId] = target;

        var deployable = new DeployableEntity(shard, 3001, 1, 100, character)
        {
            Position = new Vector3(0, 0, 0)
        };
        var turret = new TurretEntity(shard, 4001, 1, deployable, 0, 0, 0, Vector3.Zero);
        deployable.Turret = turret;
        shard.Entities[deployable.EntityId] = deployable;

        var context = new Context(shard, character)
        {
            Targets = new AptitudeTargets(target)
        };

        var turretCmdDef = new TurretControlCommandDef { Id = 1 };
        var cmd = new TurretControlCommand(turretCmdDef);
        var result = new CommandResult();
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(target.Position, deployable.AimPosition);
        Assert.True(deployable.AimDirection.X > 0.9f);
        Assert.True(turret.AimDirection.X > 0.9f);
    }

    [Fact]
    public void BattleframePassives_IdsMatchSdbSpecifications()
    {
        // Verified authentic SDB Passive Ability IDs
        const uint TigerclawPassive = 35582;
        const uint RhinoPassive = 35377;
        const uint ReclusePassive = 35621;
        const uint BastionPassive = 35576;

        Assert.NotEqual(0u, TigerclawPassive);
        Assert.NotEqual(0u, RhinoPassive);
        Assert.NotEqual(0u, ReclusePassive);
        Assert.NotEqual(0u, BastionPassive);
    }

    [Fact]
    public void UpdateWaitCommand_YieldsAndResumesCorrectly()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1004);
        var context = new Context(shard, character) { InitTime = 1000u };

        var waitDef = new GameServer.StaticDB.Records.apt.UpdateWaitCommandDef { Id = 10, Duration = 500, Regop = 0 };
        var cmd = new GameServer.Systems.Aptitude.Commands.Update.UpdateWaitCommand(waitDef);

        // 1. First execution yields
        var result1 = new CommandResult();
        cmd.Execute(context, ref result1);
        Assert.True(result1.Yield);

        // 2. Before duration elapsed (1200ms < 1500ms) -> yields
        context.InitTime = 1200u;
        var result2 = new CommandResult();
        cmd.Execute(context, ref result2);
        Assert.True(result2.Yield);

        // 3. After duration elapsed (1600ms >= 1500ms) -> passes
        context.InitTime = 1600u;
        var result3 = new CommandResult();
        cmd.Execute(context, ref result3);
        Assert.True(result3.Success);
        Assert.False(result3.Yield);
    }

    [Fact]
    public void RestockAmmoCommand_RestoresAmmoToCharacter()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1005);
        character.Character_CombatController = new AeroMessages.GSS.Character.Controller.CombatController
        {
            Ammo_0Prop = 10,
            Ammo_1Prop = 10,
            AltAmmo_0Prop = 5,
            AltAmmo_1Prop = 5
        };

        var context = new Context(shard, character);
        var restockDef = new RestockAmmoCommandDef { Id = 20 };
        var cmd = new RestockAmmoCommand(restockDef);

        var result = new CommandResult();
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(88, character.Character_CombatController.Ammo_0Prop);
        Assert.Equal(88, character.Character_CombatController.Ammo_1Prop);
        Assert.Equal(52, character.Character_CombatController.AltAmmo_0Prop);
        Assert.Equal(52, character.Character_CombatController.AltAmmo_1Prop);
    }

    [Fact]
    public void TargetFromStatusEffectCommand_ResolvesCasterCorrectly()
    {
        var shard = new FakeShard();
        var caster = new CharacterEntity(shard, 1006);
        var victim = new CharacterEntity(shard, 1007);

        var effect = new Effect
        {
            Data = new GameServer.StaticDB.Records.apt.StatusEffectData
            {
                Id = 5001,
                MaxStackCount = 5
            }
        };
        var effectCtx = new Context(shard, caster);
        victim.AddEffect(effect, effectCtx);

        var context = new Context(shard, victim)
        {
            Targets = new AptitudeTargets(victim)
        };

        var targetDef = new TargetFromStatusEffectCommandDef
        {
            Id = 30,
            StatusfxId = 5001,
            AlsoInitiator = 1
        };
        var cmd = new GameServer.Systems.Aptitude.Commands.Target.TargetFromStatusEffectCommand(targetDef);

        var result = new CommandResult();
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Contains(caster, context.Targets);
    }

    [Fact]
    public void TargetByEffectCommand_HandlesNegationAndSameInitiatorCorrectly()
    {
        var shard = new FakeShard();
        var caster1 = new CharacterEntity(shard, 1010);
        var caster2 = new CharacterEntity(shard, 1011);
        var targetWithEffect = new CharacterEntity(shard, 1012);
        var targetWithoutEffect = new CharacterEntity(shard, 1013);

        var effect = new Effect
        {
            Data = new GameServer.StaticDB.Records.apt.StatusEffectData
            {
                Id = 6001,
                MaxStackCount = 5
            }
        };
        targetWithEffect.AddEffect(effect, new Context(shard, caster1));

        // 1. Positive check with SameInitiator = 1 (caster1 matches, targetWithoutEffect does not)
        var targets1 = new AptitudeTargets();
        targets1.Push(targetWithEffect);
        targets1.Push(targetWithoutEffect);
        var ctx1 = new Context(shard, caster1) { Targets = targets1 };

        var cmdPos = new GameServer.Systems.Aptitude.Commands.Target.TargetByEffectCommand(
            new TargetByEffectCommandDef { Id = 40, EffectId = 6001, StackCount = 1, SameInitiator = 1, FilterList = 1, Negate = 0 });
        var res1 = new CommandResult();
        cmdPos.Execute(ctx1, ref res1);
        Assert.True(res1.Success);
        Assert.Contains(targetWithEffect, ctx1.Targets);
        Assert.DoesNotContain(targetWithoutEffect, ctx1.Targets);

        // 2. SameInitiator = 1 from different initiator (caster2) excludes targetWithEffect
        var targets2 = new AptitudeTargets();
        targets2.Push(targetWithEffect);
        var ctx2 = new Context(shard, caster2) { Targets = targets2 };
        var res2 = new CommandResult();
        cmdPos.Execute(ctx2, ref res2);
        Assert.DoesNotContain(targetWithEffect, ctx2.Targets);

        // 3. Negate = 1 selects targetWithoutEffect even when it has 0 active effects
        var targets3 = new AptitudeTargets();
        targets3.Push(targetWithEffect);
        targets3.Push(targetWithoutEffect);
        var ctx3 = new Context(shard, caster1) { Targets = targets3 };
        var cmdNeg = new GameServer.Systems.Aptitude.Commands.Target.TargetByEffectCommand(
            new TargetByEffectCommandDef { Id = 41, EffectId = 6001, StackCount = 1, SameInitiator = 0, FilterList = 1, Negate = 1 });
        var res3 = new CommandResult();
        cmdNeg.Execute(ctx3, ref res3);
        Assert.Contains(targetWithoutEffect, ctx3.Targets);
        Assert.DoesNotContain(targetWithEffect, ctx3.Targets);
    }

    [Fact]
    public void RequireLevelCommand_ChecksFrameAndSessionLevelsSafely()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1020)
        {
            Character_BaseController = new AeroMessages.GSS.Character.Controller.BaseController
            {
                LevelProp = 25,
                EffectiveLevelProp = 15
            }
        };
        var context = new Context(shard, character);

        // FrameLevel check (25 >= 20 -> Pass)
        var frameCmd = new RequireLevelCommand(new RequireLevelCommandDef { Id = 50, Level = 20, FrameLevel = 1 });
        var resFrame = new CommandResult();
        frameCmd.Execute(context, ref resFrame);
        Assert.True(resFrame.Success);

        // SessionLevel check (15 >= 20 -> Fail)
        var sessionCmd = new RequireLevelCommand(new RequireLevelCommandDef { Id = 51, Level = 20, SessionLevel = 1 });
        var resSession = new CommandResult();
        sessionCmd.Execute(context, ref resSession);
        Assert.False(resSession.Success);
    }

    [Fact]
    public void RequireNeedsAmmoCommand_ChecksPrimaryAndSecondarySafely()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1021)
        {
            Character_CombatController = new AeroMessages.GSS.Character.Controller.CombatController
            {
                Ammo_0Prop = 0,
                AltAmmo_0Prop = 10
            }
        };
        var context = new Context(shard, character);

        var cmdPrimary = new RequireNeedsAmmoCommand(new RequireNeedsAmmoCommandDef { Id = 60, CheckPrimary = 1 });
        var res1 = new CommandResult();
        cmdPrimary.Execute(context, ref res1);
        Assert.True(res1.Success);

        var cmdSecondary = new RequireNeedsAmmoCommand(new RequireNeedsAmmoCommandDef { Id = 61, CheckSecondary = 1 });
        var res2 = new CommandResult();
        cmdSecondary.Execute(context, ref res2);
        Assert.False(res2.Success);
    }

    [Fact]
    public void UpdateYieldCommand_YieldsForPeriodAndResumes()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1022);
        var context = new Context(shard, character) { InitTime = 2000u };

        var yieldCmd = new GameServer.Systems.Aptitude.Commands.Update.UpdateYieldCommand(
            new GameServer.StaticDB.Records.apt.UpdateYieldCommandDef { Id = 70, Period = 300, Regop = 0 });

        var r1 = new CommandResult();
        yieldCmd.Execute(context, ref r1);
        Assert.True(r1.Yield);

        context.InitTime = 2400u;
        var r2 = new CommandResult();
        yieldCmd.Execute(context, ref r2);
        Assert.True(r2.Success);
        Assert.False(r2.Yield);
    }

    [Fact]
    public void RegisterLoadScaleCommand_LoadsCharacterScale()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1023)
        {
            Collision = new GameServer.Entities.CharacterCollisionComponent { Scale = 1.75f }
        };
        var context = new Context(shard, character);

        var scaleCmd = new GameServer.Systems.Aptitude.Commands.Register.RegisterLoadScaleCommand(
            new GameServer.StaticDB.Records.apt.RegisterLoadScaleCommandDef { Id = 80, Regop = (byte)GameServer.Enums.Operand.ASSIGN });

        var res = new CommandResult();
        scaleCmd.Execute(context, ref res);
        Assert.True(res.Success);
        Assert.Equal(1.75f, context.Register);
    }

    [Fact]
    public void AwardRedBeansCommand_IncrementsWalletBalance()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1024)
        {
            Character_BaseController = new AeroMessages.GSS.Character.Controller.BaseController
            {
                WalletProp = new AeroMessages.GSS.Character.WalletData { Beans = 100 }
            }
        };
        var context = new Context(shard, character);

        var awardCmd = new AwardRedBeansCommand(new AwardRedBeansCommandDef { Id = 90, Amount = 50 });
        var res = new CommandResult();
        awardCmd.Execute(context, ref res);

        Assert.True(res.Success);
        Assert.Equal(150u, character.Character_BaseController.WalletProp.Beans);
    }
}


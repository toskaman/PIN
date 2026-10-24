using System.Numerics;
using AeroMessages.GSS.Character;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Impact;
using GameServer.Systems.Aptitude.Commands.Initiate;
using GameServer.Systems.Aptitude.Commands.Logic;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.Aptitude.Commands.Requirement;
using GameServer.Systems.Aptitude.Commands.SetFlags;
using GameServer.Systems.Aptitude.Commands.Target;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class CoreAptitudeCommandTests
{
    [Fact]
    public void TargetSingleCommand_IsolatesFirstTarget_WhenTargetsAlreadyExist()
    {
        var shard = new FakeShard();
        var initiator = new CharacterEntity(shard, 101);
        var target1 = new CharacterEntity(shard, 102);
        var target2 = new CharacterEntity(shard, 103);

        var context = new Context(shard, initiator);
        context.Targets.Push(target1);
        context.Targets.Push(target2);

        var cmdDef = new TargetSingleCommandDef { Range = 50f, StaticOnly = 0 };
        var cmd = new TargetSingleCommand(cmdDef);
        var result = new CommandResult { Success = true };

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(1, context.Targets.Count);
        Assert.Equal(target2, context.Targets.Peek());
    }

    [Fact]
    public void TargetSingleCommand_FindsTargetInAimDirection_WhenNoTargets()
    {
        var shard = new FakeShard();
        var initiator = new CharacterEntity(shard, 201)
        {
            Position = new Vector3(0, 0, 0),
            AimDirection = new Vector3(1, 0, 0)
        };
        shard.Entities[initiator.EntityId] = initiator;

        var targetInFront = new CharacterEntity(shard, 202)
        {
            Position = new Vector3(10, 0, 0)
        };
        shard.Entities[targetInFront.EntityId] = targetInFront;

        var targetBehind = new CharacterEntity(shard, 203)
        {
            Position = new Vector3(-10, 0, 0)
        };
        shard.Entities[targetBehind.EntityId] = targetBehind;

        var context = new Context(shard, initiator);
        var cmdDef = new TargetSingleCommandDef { Range = 50f, StaticOnly = 0 };
        var cmd = new TargetSingleCommand(cmdDef);
        var result = new CommandResult { Success = true };

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(1, context.Targets.Count);
        Assert.Equal(targetInFront, context.Targets.Peek());
    }

    [Fact]
    public void TimeCooldownCommand_EnforcesLocalCooldownAndExpiry()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 301);
        character.SetControllingPlayer(new TestPlayer(shard));
        shard.CurrentTimeLong = 1000;

        var context = new Context(shard, character) { AbilityId = 42 };
        var cmdDef = new TimeCooldownCommandDef { Duration = 500, CheckLocal = 1 };
        var cmd = new TimeCooldownCommand(cmdDef);
        var result = new CommandResult { Success = true };

        // 1. Initial execution starts cooldown
        cmd.Execute(context, ref result);
        Assert.True(result.Success);
        Assert.True(character.AbilityCooldowns.TryGetValue(42, out uint endTime));
        Assert.Equal(1500u, endTime);

        // 2. Immediate re-execution fails due to active cooldown
        var result2 = new CommandResult { Success = true };
        cmd.Execute(context, ref result2);
        Assert.False(result2.Success);

        // 3. After time advances past cooldown end, execution succeeds
        shard.CurrentTimeLong = 1600;
        var result3 = new CommandResult { Success = true };
        cmd.Execute(context, ref result3);
        Assert.True(result3.Success);
    }

    [Fact]
    public void RequireEnergyCommand_ValidatesCharacterEnergy()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 401);
        character.SetControllingPlayer(new TestPlayer(shard));
        shard.CurrentTimeLong = 10000;

        // EnergyParams: Max = 1000, Delay = 500, Recharge = 156, Time = CurrentTime - 10000
        character.EnergyParams = new AeroMessages.GSS.Character.Controller.EnergyParamsData
        {
            Max = 1000f,
            Delay = 500,
            Recharge = 156f,
            Time = 0
        };

        var context = new Context(shard, character);

        // Required: 200 energy -> Pass
        var reqPassDef = new RequireEnergyCommandDef { Amount = 200f, Negate = 0 };
        var cmdPass = new RequireEnergyCommand(reqPassDef);
        var resPass = new CommandResult { Success = true };
        cmdPass.Execute(context, ref resPass);
        Assert.True(resPass.Success);

        // Required: 2000 energy -> Fail (Max is 1000)
        var reqFailDef = new RequireEnergyCommandDef { Amount = 2000f, Negate = 0 };
        var cmdFail = new RequireEnergyCommand(reqFailDef);
        var resFail = new CommandResult { Success = true };
        cmdFail.Execute(context, ref resFail);
        Assert.False(resFail.Success);
    }

    [Fact]
    public void ConsumeEnergyCommand_DeductsEnergy()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 501);
        character.SetControllingPlayer(new TestPlayer(shard));
        shard.CurrentTimeLong = 20000;
        character.EnergyParams = new AeroMessages.GSS.Character.Controller.EnergyParamsData
        {
            Max = 1000f,
            Delay = 500,
            Recharge = 100f,
            Time = 0
        };

        float initialEnergy = character.CurrentEnergy;
        Assert.True(initialEnergy >= 900f);

        var context = new Context(shard, character);
        var consumeDef = new ConsumeEnergyCommandDef { Amount = 300f, OnTargets = 0 };
        var cmd = new ConsumeEnergyCommand(consumeDef);
        var result = new CommandResult { Success = true };

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        float remainingEnergy = character.CurrentEnergy;
        Assert.InRange(remainingEnergy, initialEnergy - 305f, initialEnergy - 295f);
    }

    [Fact]
    public void HealDamageCommand_RestoresHealthOnCharacter()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 601);
        character.SetControllingPlayer(new TestPlayer(shard));
        character.SetMaxHealth(2000, true);
        character.SetCurrentHealth(500);

        var context = new Context(shard, character);
        context.Targets.Push(character);

        var healDef = new HealDamageCommandDef { Healpoints = 400 };
        var cmd = new HealDamageCommand(healDef);
        var result = new CommandResult { Success = true };

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(900, character.CurrentHealth);
    }

    [Fact]
    public void CombatFlagsCommand_SetsFlagsAndNeverLocksCamera()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 701);
        character.SetControllingPlayer(new TestPlayer(shard));

        var context = new Context(shard, character);
        var flagsDef = new CombatFlagsCommandDef
        {
            RestrictMovement = 1,
            RestrictWeapon = 1,
            ImmuneFalldamage = 1
        };
        var cmd = new CombatFlagsCommand(flagsDef);
        var result = new CommandResult { Success = true };

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        var activeFlags = character.Character_CombatController.CombatFlagsProp.Value;
        Assert.True(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_movement));
        Assert.True(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_weapon));
        Assert.True(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.immune_falldamage));

        // Verify camera is NEVER locked by generic combat flags
        Assert.False(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_camera));

        // Verify Reset restores 0
        cmd.Reset(context);
        Assert.Equal((CombatFlagsData.CharacterCombatFlags)0, character.Character_CombatController.CombatFlagsProp.Value);
    }

    [Fact]
    public void ReturnCommand_SetsResultFlagsAndStatusCode()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 801);
        var context = new Context(shard, character);

        var returnDef = new ReturnCommandDef
        {
            ReturnSuccess = 1,
            ReturnHalt = 1,
            ReturnYield = 0,
            ReturnStatus = 42
        };
        var cmd = new ReturnCommand(returnDef);
        var result = new CommandResult();

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.True(result.Halt);
        Assert.False(result.Yield);
        Assert.Equal((StatusCode)42, result.StatusCode);
    }
}

using AeroMessages.GSS.Character.View;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Activation;
using GameServer.Systems.Aptitude.Commands.Duration;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class DurationAndActivationCommandTests
{
    [Fact]
    public void ActivationDurationCommand_WhenOngoingInteraction_Passes()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6001);
        var target = new CharacterEntity(shard, 6002)
        {
            Interaction = new InteractionComponent { DurationMs = 5000 }
        };

        var context = new Context(shard, character)
        {
            AbilityId = 1234,
            InitTime = shard.CurrentTime
        };
        context.Targets.Push(target);

        var cmdDef = new ActivationDurationCommandDef
        {
            Id = 32,
            AbilityId = 1234,
            Activated = 1
        };

        var cmd = new ActivationDurationCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
    }

    [Fact]
    public void ActivationDurationCommand_WhenInteractionExpired_Fails()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6003);
        var target = new CharacterEntity(shard, 6004)
        {
            Interaction = new InteractionComponent { DurationMs = 2000 }
        };

        var context = new Context(shard, character)
        {
            AbilityId = 1234,
            InitTime = shard.CurrentTime - 3000 // Expired
        };
        context.Targets.Push(target);

        var cmdDef = new ActivationDurationCommandDef
        {
            Id = 32,
            AbilityId = 1234,
            Activated = 1
        };

        var cmd = new ActivationDurationCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.False(result.Success);
    }

    [Fact]
    public void TimedActivationCommand_WhenMovingAndCancelOnMove_Fails()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6005);
        character.MovementStateContainer.Movement = true;

        var context = new Context(shard, character);
        var cmdDef = new TimedActivationCommandDef
        {
            Id = 22,
            Duration = 2000,
            CancelOnMove = 1
        };

        var cmd = new TimedActivationCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.False(result.Success);
    }

    [Fact]
    public void TimedActivationCommand_WhenStationary_Passes()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6006);
        character.MovementStateContainer.Movement = false;
        character.MovementStateContainer.Sprint = false;

        var context = new Context(shard, character);
        var cmdDef = new TimedActivationCommandDef
        {
            Id = 22,
            Duration = 2000,
            CancelOnMove = 1
        };

        var cmd = new TimedActivationCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
    }

    [Fact]
    public void BattleFrameDurationCommand_MatchesArchetype_RespectsNegate()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6007);

        // Default chassis/loadout is null, Classtype 0 matches any
        var context = new Context(shard, character);

        var cmdDef = new BattleFrameDurationCommandDef
        {
            Id = 35,
            Classtype = 0,
            Negate = 0
        };

        var cmd = new BattleFrameDurationCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        var negateDef = new BattleFrameDurationCommandDef
        {
            Id = 35,
            Classtype = 0,
            Negate = 1
        };
        var negateCmd = new BattleFrameDurationCommand(negateDef);
        var negateResult = default(CommandResult);
        negateCmd.Execute(context, ref negateResult);
        Assert.False(negateResult.Success);
    }

    [Fact]
    public void ShootingDurationCommand_DetectsBurstState()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6008)
        {
            Character_CombatView = new CombatView
            {
                WeaponBurstFiredProp = 500,
                WeaponBurstEndedProp = 200
            }
        };

        var context = new Context(shard, character);

        // Active shooting: Ended = 0
        var activeDef = new ShootingDurationCommandDef { Id = 95, Ended = 0, Negate = 0 };
        var activeCmd = new ShootingDurationCommand(activeDef);
        var activeResult = default(CommandResult);
        activeCmd.Execute(context, ref activeResult);
        Assert.True(activeResult.Success);

        // Ended = 1 should fail while shooting
        var endedDef = new ShootingDurationCommandDef { Id = 95, Ended = 1, Negate = 0 };
        var endedCmd = new ShootingDurationCommand(endedDef);
        var endedResult = default(CommandResult);
        endedCmd.Execute(context, ref endedResult);
        Assert.False(endedResult.Success);

        // Now end burst
        character.Character_CombatView.WeaponBurstEndedProp = 600;
        endedResult = default;
        endedCmd.Execute(context, ref endedResult);
        Assert.True(endedResult.Success);
    }

    [Fact]
    public void ForcedMovementDurationCommand_DetectsForcedMovementAndKnockdown()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6009);
        var context = new Context(shard, character);

        var cmdDef = new ForcedMovementDurationCommandDef { Id = 224, Negate = 0 };
        var cmd = new ForcedMovementDurationCommand(cmdDef);

        // Normal state: fails
        var result = default(CommandResult);
        cmd.Execute(context, ref result);
        Assert.False(result.Success);

        // IsInForcedMovement = true: passes
        character.IsInForcedMovement = true;
        result = default;
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        // Knockdown movestate: passes
        character.IsInForcedMovement = false;
        character.MovementStateContainer.MovementStateValue = (ushort)((byte)Movestate.Knockdown << 8);
        result = default;
        cmd.Execute(context, ref result);
        Assert.True(result.Success);
    }
}

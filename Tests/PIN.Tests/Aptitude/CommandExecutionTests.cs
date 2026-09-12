using System;
using System.Numerics;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Damage;
using GameServer.Systems.Aptitude.Commands.Deployable;
using GameServer.Systems.Aptitude.Commands.Effect;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class CommandExecutionTests
{
    [Fact]
    public void DeployableUpgradeCommand_UpgradesTargetDeployableLevel()
    {
        var shard = new FakeShard();
        var deployable = new DeployableEntity(shard, 5001, 10, 20);
        Assert.Equal(0, deployable.Level);

        var context = new Context(shard, deployable);
        context.Targets.Push(deployable);

        var cmdDef = new DeployableUpgradeCommandDef { Id = 100 };
        var command = new DeployableUpgradeCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal((byte)1, deployable.Level);
        Assert.Equal(1u, deployable.Deployable_ObserverView.ScalingLevelProp);

        // Execute a second time to verify level increments
        command.Execute(context, ref result);
        Assert.Equal((byte)2, deployable.Level);
        Assert.Equal(2u, deployable.Deployable_ObserverView.ScalingLevelProp);
    }

    [Fact]
    public void DeployableUpgradeCommand_WhenSelfIsDeployable_UpgradesSelfLevel()
    {
        var shard = new FakeShard();
        var deployable = new DeployableEntity(shard, 5002, 10, 20);
        var context = new Context(shard, deployable); // No targets pushed, Self is deployable

        var cmdDef = new DeployableUpgradeCommandDef { Id = 101 };
        var command = new DeployableUpgradeCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal((byte)1, deployable.Level);
    }

    [Fact]
    public void BombardmentCommand_QueuesPendingAbilityProjectileOnCharacter()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6001)
        {
            Position = new Vector3(0, 0, 0)
        };
        shard.Entities[character.EntityId] = character;

        var context = new Context(shard, character)
        {
            InitTime = 5000,
            ExecutionId = Guid.NewGuid()
        };

        var cmdDef = new BombardmentCommandDef
        {
            Id = 200,
            Ammotype = 888,
            Damage = 250f,
            Range = 75f,
            Spread = 0.08f,
            Burstcount = 4
        };

        var command = new BombardmentCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);

        var consumed = character.TryConsumeAbilityProjectile(5000);
        Assert.NotNull(consumed);
        Assert.Equal(888u, consumed.Value.AmmoType);
        Assert.Equal(250f, consumed.Value.Damage);
        Assert.Equal(75f, consumed.Value.Range);
        Assert.Equal(0.08f, consumed.Value.Spread);
        Assert.Equal((byte)4, consumed.Value.BurstCount);
        Assert.Equal(context.ExecutionId, consumed.Value.ExecutionId);
    }

    [Fact]
    public void ApplyAndRemoveClientStatusEffectCommand_ExecuteGracefully()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 6002);
        var context = new Context(shard, character);

        var applyDef = new ApplyClientStatusEffectCommandDef
        {
            Id = 300,
            StatusEffectId = 0, // Effect 0 is safely ignored
            ApplyToSelf = 1
        };
        var applyCmd = new ApplyClientStatusEffectCommand(applyDef);
        var applyResult = default(CommandResult);
        applyCmd.Execute(context, ref applyResult);
        Assert.True(applyResult.Success);

        var removeDef = new RemoveClientStatusEffectCommandDef
        {
            Id = 301,
            StatusEffectId = 0,
            ApplyToSelf = 1
        };
        var removeCmd = new RemoveClientStatusEffectCommand(removeDef);
        var removeResult = default(CommandResult);
        removeCmd.Execute(context, ref removeResult);
        Assert.True(removeResult.Success);
    }
}

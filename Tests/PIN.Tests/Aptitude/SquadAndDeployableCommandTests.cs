using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Deployable;
using GameServer.Systems.Aptitude.Commands.Requirement;
using GameServer.Systems.Aptitude.Commands.Target;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class SquadAndDeployableCommandTests
{
    [Fact]
    public void DeployableUpgradeCommand_UpgradesTargetDeployable()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        var deployable = new DeployableEntity(shard, 2001, 10, 0, character);

        var initialLevel = deployable.Level;
        var context = new Context(shard, character);
        context.Targets.Push(deployable);

        var cmdDef = new DeployableUpgradeCommandDef { Id = 211 };
        var cmd = new DeployableUpgradeCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal((byte)(initialLevel + 1), deployable.Level);
    }

    [Fact]
    public void DeployableUpgradeCommand_UpgradesSelfWhenNoTargets()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1002);
        var deployable = new DeployableEntity(shard, 2002, 10, 0, character);

        var initialLevel = deployable.Level;
        var context = new Context(shard, deployable);

        var cmdDef = new DeployableUpgradeCommandDef { Id = 211 };
        var cmd = new DeployableUpgradeCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal((byte)(initialLevel + 1), deployable.Level);
    }

    [Fact]
    public void TargetOwnedDeployablesCommand_PushesOwnedDeployables()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1003);
        var dep1 = new DeployableEntity(shard, 2003, 10, 0, character);
        var dep2 = new DeployableEntity(shard, 2004, 10, 0, character);

        character.OwnedDeployables.Add(dep1);
        character.OwnedDeployables.Add(dep2);

        var context = new Context(shard, character);
        var cmdDef = new TargetOwnedDeployablesCommandDef { Id = 272 };
        var cmd = new TargetOwnedDeployablesCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(2, context.Targets.Count);
        Assert.Contains(dep1, context.Targets);
        Assert.Contains(dep2, context.Targets);
    }

    [Fact]
    public void TargetPassengersCommand_TargetsOnlyPassengersExcludingDriver()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 50001);
        vehicle.Load(new VehicleInfoResult
        {
            VehicleId = 101,
            MaxHitPoints = 2000,
            HasDriverSeat = true,
            MaxPassengers = 2
        });

        var driverPlayer = new TestPlayer(shard);
        var driverChar = new CharacterEntity(shard, 3001)
        {
            Player = driverPlayer,
            Position = Vector3.Zero
        };
        driverPlayer.CharacterEntity = driverChar;

        var passPlayer = new TestPlayer(shard);
        var passChar = new CharacterEntity(shard, 3002)
        {
            Player = passPlayer,
            Position = Vector3.Zero
        };
        passPlayer.CharacterEntity = passChar;

        vehicle.AddOccupant(driverChar);
        vehicle.AddOccupant(passChar);

        var context = new Context(shard, vehicle);
        var cmdDef = new TargetPassengersCommandDef { Id = 152, FailNone = 1, Filter = 0 };
        var cmd = new TargetPassengersCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(context.Targets);
        Assert.Contains(passChar, context.Targets);
        Assert.DoesNotContain(driverChar, context.Targets);
    }

    [Fact]
    public void TargetSquadmatesCommand_DiscoversAllCharactersInSameSquad()
    {
        var shard = new FakeShard();
        var char1 = new CharacterEntity(shard, 4001) { SquadId = 42 };
        var char2 = new CharacterEntity(shard, 4002) { SquadId = 42 };
        var char3 = new CharacterEntity(shard, 4003) { SquadId = 99 };

        shard.Entities[char1.EntityId] = char1;
        shard.Entities[char2.EntityId] = char2;
        shard.Entities[char3.EntityId] = char3;

        var context = new Context(shard, char1);
        var cmdDef = new TargetSquadmatesCommandDef { Id = 153, FailNone = 1, Filter = 0 };
        var cmd = new TargetSquadmatesCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(2, context.Targets.Count);
        Assert.Contains(char1, context.Targets);
        Assert.Contains(char2, context.Targets);
        Assert.DoesNotContain(char3, context.Targets);
    }

    [Fact]
    public void TargetSquadmatesCommand_FiltersFormerTargets()
    {
        var shard = new FakeShard();
        var char1 = new CharacterEntity(shard, 4004) { SquadId = 42 };
        var char2 = new CharacterEntity(shard, 4005) { SquadId = 42 };
        var char3 = new CharacterEntity(shard, 4006) { SquadId = 88 };

        var context = new Context(shard, char1);
        context.Targets.Push(char1);
        context.Targets.Push(char2);
        context.Targets.Push(char3);

        var cmdDef = new TargetSquadmatesCommandDef { Id = 153, FailNone = 1, Filter = 1 };
        var cmd = new TargetSquadmatesCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(2, context.Targets.Count);
        Assert.Contains(char1, context.Targets);
        Assert.Contains(char2, context.Targets);
        Assert.DoesNotContain(char3, context.Targets);
    }

    [Fact]
    public void RequireSquadLeaderCommand_PassesForLeaderAndFailsForNonLeader()
    {
        var shard = new FakeShard();
        var leader = new CharacterEntity(shard, 4010) { SquadId = 42, IsSquadLeader = true };
        var member = new CharacterEntity(shard, 4011) { SquadId = 42, IsSquadLeader = false };

        var leaderContext = new Context(shard, leader);
        var memberContext = new Context(shard, member);

        var cmdDef = new RequireSquadLeaderCommandDef { Id = 353, FailNone = 1, Negate = 0 };
        var cmd = new RequireSquadLeaderCommand(cmdDef);

        var leaderResult = default(CommandResult);
        cmd.Execute(leaderContext, ref leaderResult);
        Assert.True(leaderResult.Success);

        var memberResult = default(CommandResult);
        cmd.Execute(memberContext, ref memberResult);
        Assert.False(memberResult.Success);

        var negateDef = new RequireSquadLeaderCommandDef { Id = 353, FailNone = 1, Negate = 1 };
        var negateCmd = new RequireSquadLeaderCommand(negateDef);

        var negateMemberResult = default(CommandResult);
        negateCmd.Execute(memberContext, ref negateMemberResult);
        Assert.True(negateMemberResult.Success);
    }
}

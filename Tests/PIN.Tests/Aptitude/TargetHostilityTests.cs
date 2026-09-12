using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.GSS;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Target;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class TargetHostilityTests
{
    [Fact]
    public void TargetHostilesCommand_KeepsHostilesAndRemovesFriendlies()
    {
        var shard = new FakeShard();
        var initiator = new CharacterEntity(shard, 1001)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        var friendly = new CharacterEntity(shard, 1002)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        var hostile = new CharacterEntity(shard, 1003)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 2 }
        };

        var context = new Context(shard, initiator);
        context.Targets.Push(initiator);
        context.Targets.Push(friendly);
        context.Targets.Push(hostile);

        var cmdDef = new TargetHostilesCommandDef
        {
            Id = 10,
            IncludeSelf = 0,
            IncludeInitiator = 0,
            IncludeOwner = 0,
            FailNoTargets = 1
        };

        var cmd = new TargetHostilesCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(context.Targets);
        Assert.Contains(hostile, context.Targets);
        Assert.DoesNotContain(friendly, context.Targets);
        Assert.DoesNotContain(initiator, context.Targets);
        Assert.Equal(3, context.FormerTargets.Count);
    }

    [Fact]
    public void TargetHostilesCommand_FailsWhenNoHostilesAndFailNoTargetsSet()
    {
        var shard = new FakeShard();
        var initiator = new CharacterEntity(shard, 1001)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        var friendly = new CharacterEntity(shard, 1002)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };

        var context = new Context(shard, initiator);
        context.Targets.Push(friendly);

        var cmdDef = new TargetHostilesCommandDef
        {
            Id = 11,
            IncludeSelf = 0,
            IncludeInitiator = 0,
            IncludeOwner = 0,
            FailNoTargets = 1
        };

        var cmd = new TargetHostilesCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.False(result.Success);
        Assert.Empty(context.Targets);
    }

    [Fact]
    public void TargetFriendliesCommand_KeepsFriendliesAndRemovesHostiles()
    {
        var shard = new FakeShard();
        var initiator = new CharacterEntity(shard, 2001)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        var ally = new CharacterEntity(shard, 2002)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        var enemy = new CharacterEntity(shard, 2003)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 2 }
        };

        var context = new Context(shard, initiator);
        context.Targets.Push(initiator);
        context.Targets.Push(ally);
        context.Targets.Push(enemy);

        var cmdDef = new TargetFriendliesCommandDef
        {
            Id = 20,
            IncludeSelf = 0,
            IncludeInitiator = 0,
            IncludeOwner = 0,
            FailNoTargets = 1
        };

        var cmd = new TargetFriendliesCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(context.Targets);
        Assert.Contains(ally, context.Targets);
        Assert.DoesNotContain(enemy, context.Targets);
        Assert.DoesNotContain(initiator, context.Targets);
    }

    [Fact]
    public void TargetFriendliesCommand_IncludesSelfWhenConfigured()
    {
        var shard = new FakeShard();
        var initiator = new CharacterEntity(shard, 2004)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };

        var context = new Context(shard, initiator);
        context.Targets.Push(initiator);

        var cmdDef = new TargetFriendliesCommandDef
        {
            Id = 21,
            IncludeSelf = 1,
            IncludeInitiator = 1,
            IncludeOwner = 1,
            FailNoTargets = 1
        };

        var cmd = new TargetFriendliesCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(context.Targets);
        Assert.Contains(initiator, context.Targets);
    }

    [Fact]
    public void TargetByHostilityCommand_FiltersByHostilityAndExcludeMode()
    {
        var shard = new FakeShard();
        var player = new CharacterEntity(shard, 3001)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        var ally = new CharacterEntity(shard, 3002)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        var enemy = new CharacterEntity(shard, 3003)
        {
            HostilityInfo = new HostilityInfoData { FactionId = 2 }
        };

        // FilterType 1 = Hostile
        var contextHostile = new Context(shard, player);
        contextHostile.Targets.Push(player);
        contextHostile.Targets.Push(ally);
        contextHostile.Targets.Push(enemy);

        var hostileDef = new TargetByHostilityCommandDef
        {
            Id = 30,
            FilterType = 1,
            CompareFromInitiator = 1,
            ExcludeMode = 0,
            IncludeSelf = 0,
            IncludeInitiator = 0,
            IncludeOwner = 0,
            FailNoTargets = 1
        };

        var hostileCmd = new TargetByHostilityCommand(hostileDef);
        var hostileResult = default(CommandResult);
        hostileCmd.Execute(contextHostile, ref hostileResult);

        Assert.True(hostileResult.Success);
        Assert.Single(contextHostile.Targets);
        Assert.Contains(enemy, contextHostile.Targets);

        // FilterType 0 = Friendly
        var contextFriendly = new Context(shard, player);
        contextFriendly.Targets.Push(player);
        contextFriendly.Targets.Push(ally);
        contextFriendly.Targets.Push(enemy);

        var friendlyDef = new TargetByHostilityCommandDef
        {
            Id = 31,
            FilterType = 0,
            CompareFromInitiator = 1,
            ExcludeMode = 0,
            IncludeSelf = 0,
            IncludeInitiator = 0,
            IncludeOwner = 0,
            FailNoTargets = 1
        };

        var friendlyCmd = new TargetByHostilityCommand(friendlyDef);
        var friendlyResult = default(CommandResult);
        friendlyCmd.Execute(contextFriendly, ref friendlyResult);

        Assert.True(friendlyResult.Success);
        Assert.Single(contextFriendly.Targets);
        Assert.Contains(ally, contextFriendly.Targets);

        // FilterType 1 (Hostile) with ExcludeMode = 1 (Invert -> keep non-hostiles)
        var contextInvert = new Context(shard, player);
        contextInvert.Targets.Push(player);
        contextInvert.Targets.Push(ally);
        contextInvert.Targets.Push(enemy);

        var invertDef = new TargetByHostilityCommandDef
        {
            Id = 32,
            FilterType = 1,
            CompareFromInitiator = 1,
            ExcludeMode = 1,
            IncludeSelf = 0,
            IncludeInitiator = 0,
            IncludeOwner = 0,
            FailNoTargets = 1
        };

        var invertCmd = new TargetByHostilityCommand(invertDef);
        var invertResult = default(CommandResult);
        invertCmd.Execute(contextInvert, ref invertResult);

        Assert.True(invertResult.Success);
        Assert.Single(contextInvert.Targets);
        Assert.Contains(ally, contextInvert.Targets);
        Assert.DoesNotContain(enemy, contextInvert.Targets);
    }
}

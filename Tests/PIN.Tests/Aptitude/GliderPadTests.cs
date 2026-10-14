using System;
using System.Numerics;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Impact;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class GliderPadTests
{
    [Fact]
    public void ForcePushCommand_Execute_SetsAirborneAndForcedMovement_AndRegistersActive()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard)
        {
            RequestedClientTime = 2500000000
        };
        var character = new CharacterEntity(shard, 1001)
        {
            Velocity = Vector3.Zero
        };
        character.SetControllingPlayer(player);

        var cmdDef = new ForcePushCommandDef
        {
            Id = 1509142,
            Strength = 45f,
            Loft = 1f
        };
        var command = new ForcePushCommand(cmdDef);
        var context = new Context(shard, character)
        {
            InitTime = 2500000010
        };
        context.Targets.Push(character);

        var result = default(CommandResult);
        int initialPackets = player.SequencedMessages.Count;

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.True(character.IsAirborne);
        Assert.True(character.IsInForcedMovement);
        Assert.True(character.GliderActivationTime > 0);
        Assert.Equal(45f, character.Velocity.Z);
        Assert.True(context.Actives.ContainsKey(command));
        Assert.True(player.SequencedMessages.Count > initialPackets, "Expected ForcedMovement packet queued for player");
    }

    [Fact]
    public void ForcePushCommand_OnRemove_ClearsIsInForcedMovement_AndSendsForcedMovementCancelled()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard)
        {
            RequestedClientTime = 2500000000
        };
        var character = new CharacterEntity(shard, 1001);
        character.SetControllingPlayer(player);

        var cmdDef = new ForcePushCommandDef
        {
            Id = 1509142
        };
        var command = new ForcePushCommand(cmdDef);
        var context = new Context(shard, character)
        {
            InitTime = 2500000000
        };
        context.Targets.Push(character);

        var result = default(CommandResult);
        command.Execute(context, ref result);
        Assert.True(character.IsInForcedMovement);

        int packetsBeforeRemove = player.SequencedMessages.Count;

        command.OnRemove(context, null!);

        Assert.False(character.IsInForcedMovement);
        Assert.True(player.SequencedMessages.Count > packetsBeforeRemove, "Expected ForcedMovementCancelled packet queued for player");
    }

    [Fact]
    public void ForcePushCommand_PrefersClientClock_WhenInitTimeIsServerTime()
    {
        var shard = new FakeShard();
        uint clientUptime = 2700000000;
        var player = new TestPlayer(shard)
        {
            RequestedClientTime = clientUptime
        };
        var character = new CharacterEntity(shard, 1002);
        character.SetControllingPlayer(player);

        var cmdDef = new ForcePushCommandDef
        {
            Id = 1509142
        };
        var command = new ForcePushCommand(cmdDef);

        // InitTime is server uptime (e.g. 50,000 ms), completely different from clientUptime
        var context = new Context(shard, character)
        {
            InitTime = 50000
        };
        context.Targets.Push(character);

        var result = default(CommandResult);
        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.True(character.IsInForcedMovement);
        Assert.False(player.SequencedMessages.IsEmpty);
    }
}

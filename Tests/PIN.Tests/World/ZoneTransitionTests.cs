using System;
using System.Numerics;
using Aero.Gen;
using Aero.Protocol;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Generic;
using GameServer;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Packets;
using GameServer.Systems.Admin;
using GameServer.Systems.Admin.Commands;
using GameServer.Systems.World;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.World;

public class ZoneTransitionTests
{
    [Theory]
    [InlineData(1030u, 0u, 55u)]
    [InlineData(162u, 0u, 72u)]
    [InlineData(1030u, 99u, 99u)]
    [InlineData(162u, 99u, 99u)]
    public void DirectTransition_ResolvesArrivalHubWithoutOverridingExplicitOutpost(uint zoneId, uint requested, uint expected)
    {
        using var shard = new FakeShard();
        var player = new TestPlayer(shard) { CurrentZone = DataUtils.GetZone(448) };
        ZoneBorderTransition? observed = null;
        shard.ZoneTransitions.PlayerTransitioned += (_, transition) => observed = transition;

        Assert.True(shard.ZoneTransitions.TryTransitionPlayer(player, zoneId, requested));
        Assert.NotNull(observed);
        Assert.Equal(expected, observed.TargetOutpostId);
    }

    [Fact]
    public void ZoneTransitionService_DefaultTransitions_AreSeededCorrectly()
    {
        var shard = new FakeShard();
        var service = shard.ZoneTransitions;

        var transitions448 = service.GetTransitions(448);
        Assert.NotEmpty(transitions448);
        Assert.Contains(transitions448, t => t.TargetZoneId == 1030); // Sertao gateway
        Assert.Contains(transitions448, t => t.TargetZoneId == 162);  // Diamond Head dropship

        var transitions1030 = service.GetTransitions(1030);
        Assert.NotEmpty(transitions1030);
        Assert.Contains(transitions1030, t => t.TargetZoneId == 448); // Return to New Eden
    }

    [Fact]
    public void ZoneTransitionService_CheckTransition_DetectsInsideRadius_IgnoresOutsideRadius()
    {
        var shard = new FakeShard();
        var service = shard.ZoneTransitions;

        // Trigger is at (500, 1500, 200) with radius 30
        var insidePos = new Vector3(510f, 1505f, 202f);
        var outsidePos = new Vector3(0f, 0f, 0f);

        var matchInside = service.CheckTransition(448, insidePos);
        Assert.NotNull(matchInside);
        Assert.Equal(1030u, matchInside.TargetZoneId);

        var matchOutside = service.CheckTransition(448, outsidePos);
        Assert.Null(matchOutside);

        // Different zone should not trigger even at same coords
        var matchWrongZone = service.CheckTransition(9999, insidePos);
        Assert.Null(matchWrongZone);
    }

    [Fact]
    public void ZoneTransitionService_TryTransitionPlayer_UpdatesPlayerZoneAndStatus()
    {
        var shard = new FakeShard();
        var service = shard.ZoneTransitions;
        var player = new TestPlayer(shard);
        player.CurrentZone = DataUtils.GetZone(448);
        player.Status = IPlayer.PlayerStatus.Playing;

        bool eventFired = false;
        IPlayer? transitionedPlayer = null;
        ZoneBorderTransition? transitionedDetails = null;

        service.PlayerTransitioned += (p, t) =>
        {
            eventFired = true;
            transitionedPlayer = p;
            transitionedDetails = t;
        };

        bool result = service.TryTransitionPlayer(player, 1030);
        Assert.True(result);
        Assert.True(eventFired);
        Assert.Same(player, transitionedPlayer);
        Assert.NotNull(transitionedDetails);
        Assert.Equal(1030u, player.CurrentZone.ID);
        Assert.Equal(IPlayer.PlayerStatus.Loading, player.Status);
    }

    [Fact]
    public void ZoneTransitionService_ProcessPlayerMovement_EnforcesDebounceCooldown()
    {
        var shard = new FakeShard();
        var service = shard.ZoneTransitions;
        var player = new TestPlayer(shard);
        player.CurrentZone = DataUtils.GetZone(448);
        player.Status = IPlayer.PlayerStatus.Playing;

        var insidePos = new Vector3(505f, 1500f, 200f);

        // First transition succeeds
        bool first = service.ProcessPlayerMovement(player, insidePos);
        Assert.True(first);

        // Immediate second check at same location should be debounced
        bool second = service.ProcessPlayerMovement(player, insidePos);
        Assert.False(second);
    }

    [Fact]
    public void ZoneServerCommand_ExecutesTransition_WithValidParameters()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        player.CurrentZone = DataUtils.GetZone(448);
        player.Status = IPlayer.PlayerStatus.Playing;

        var cmd = new ZoneServerCommand();
        var context = new ServerCommandContext
        {
            Shard = shard,
            SourcePlayer = player
        };

        cmd.Execute(["162"], context);
        Assert.Equal(162u, player.CurrentZone.ID);
    }

    [Fact]
    public void Arcporter_RequestTransfer_InitiatesZoneTransition()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        player.CurrentZone = DataUtils.GetZone(448);
        player.Status = IPlayer.PlayerStatus.Playing;

        var character = new GameServer.Entities.Character.CharacterEntity(shard, 10009, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var controller = new BaseController();
        var logger = new LoggerConfiguration().CreateLogger();
        controller.Init(player, player, shard, logger);

        var packet = PackAero(new RequestTransfer { ZoneId = 1030 });
        controller.RequestTransfer(player, player, character.EntityId, packet);

        Assert.Equal(1030u, player.CurrentZone.ID);
        Assert.Equal(IPlayer.PlayerStatus.Loading, player.Status);
        player.NetChannels[ChannelType.Matrix].Process(default);
        Assert.NotEmpty(player.SentPackets);
    }

    [Fact]
    public void Arcporter_RequestLeaveZone_SendsExitZone()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        player.CurrentZone = DataUtils.GetZone(448);
        player.Status = IPlayer.PlayerStatus.Playing;

        var character = new GameServer.Entities.Character.CharacterEntity(shard, 10010, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var controller = new GenericShard();
        var logger = new LoggerConfiguration().CreateLogger();
        controller.Init(player, player, shard, logger);

        controller.RequestLeaveZone(player, player, character.EntityId, new GamePacket(default, Array.Empty<byte>()));

        player.NetChannels[ChannelType.Matrix].Process(default);
        Assert.NotEmpty(player.SentPackets);
    }

    private static GamePacket PackAero<T>(T aeroObj)
        where T : IAero
    {
        var bytes = new byte[aeroObj.GetPackedSize()];
        aeroObj.Pack(bytes);
        return new GamePacket(default, bytes);
    }
}

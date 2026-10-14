using System.Net;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Physics;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.World;

public class NetworkPlayerZoneExitTests
{
    private static void EnablePhysics(FakeShard shard)
    {
        shard.Physics = new PhysicsEngine(new PhysicsEngineSettings
        {
            ZoneId = 1030,
            MapsPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\maps",
            AssetDBPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\assetdb",
            LoadMapsCollision = false,
        }, shard.EventBus);
    }

    [Fact]
    public void SameShardReentry_RestoresRemovedPhysicsBodyExactlyOnce()
    {
        using var shard = new FakeShard();
        EnablePhysics(shard);
        var (player, character) = CreatePlayer(shard);
        shard.Physics.CreateKineticEntity(character);
        Assert.Equal(1, shard.Physics.Simulation.Bodies.ActiveSet.Count);

        NetworkPlayer.BeginExitZone(player);
        Assert.False(shard.Physics.HasEntity(character));
        Assert.Equal(0, shard.Physics.Simulation.Bodies.ActiveSet.Count);

        player.RegisterZoneCharacter();
        player.RegisterZoneCharacter();

        Assert.True(shard.Physics.HasEntity(character));
        var body = shard.Physics._entityIdToBody[character.EntityId];
        Assert.True(shard.Physics.Simulation.Bodies.BodyExists(body));
        Assert.Equal(1, shard.Physics.Simulation.Bodies.ActiveSet.Count);
        player.ExitZoneAck();
        Assert.True(shard.Physics.Simulation.Bodies.BodyExists(body));
    }

    [Fact]
    public void DestinationRegistration_PreservesPrecreatedPhysicsBody()
    {
        using var destination = new FakeShard();
        EnablePhysics(destination);
        var (player, character) = CreatePlayer(destination);
        var originalBody = destination.Physics.CreateKineticEntity(character);

        player.RegisterZoneCharacter();
        player.RegisterZoneCharacter();

        Assert.Equal(originalBody, destination.Physics._entityIdToBody[character.EntityId]);
        Assert.True(destination.Physics.Simulation.Bodies.BodyExists(originalBody));
        Assert.Equal(1, destination.Physics.Simulation.Bodies.ActiveSet.Count);
    }

    private static (NetworkPlayer Player, CharacterEntity Character) CreatePlayer(FakeShard shard)
    {
        var player = new NetworkPlayer(new IPEndPoint(IPAddress.Loopback, 21345), 7, shard.Logger);
        player.Init(shard);
        var character = new CharacterEntity(shard, 0x123400);
        typeof(NetworkPlayer).GetProperty(nameof(NetworkPlayer.CharacterEntity))!.SetValue(player, character);
        shard.Entities[character.EntityId] = character;
        shard.Clients[player.SocketId] = player;
        return (player, character);
    }

    [Fact]
    public void ExitZoneAck_AfterDestinationRegistration_DoesNotRemoveDestination()
    {
        using var source = new FakeShard();
        using var destination = new FakeShard { ZoneId = 1030 };
        var (player, character) = CreatePlayer(source);
        NetworkPlayer.BeginExitZone(player);
        ((IShard)source).DetachPlayer(player);
        player.ReassignShard(destination);
        character.RehomeTo(destination);
        ((IShard)destination).AttachPlayer(player);
        destination.Entities[character.EntityId] = character;

        player.ExitZoneAck();
        player.ExitZoneAck();

        Assert.False(source.Entities.ContainsKey(character.EntityId));
        Assert.Same(character, destination.Entities[character.EntityId]);
        Assert.Same(player, destination.Clients[player.SocketId]);
    }

    [Fact]
    public void ExitZoneAck_WithoutPendingExit_DoesNotRemoveLiveCharacter()
    {
        using var shard = new FakeShard();
        var (player, character) = CreatePlayer(shard);

        player.ExitZoneAck();

        Assert.Same(character, shard.Entities[character.EntityId]);
    }

    [Fact]
    public void BeginExitZone_WithoutFollowingEnterZone_CleansOriginalEntity()
    {
        using var shard = new FakeShard();
        var (player, character) = CreatePlayer(shard);

        NetworkPlayer.BeginExitZone(player);

        Assert.False(shard.Entities.ContainsKey(character.EntityId));
        player.ExitZoneAck();
        player.ExitZoneAck();
        Assert.False(shard.Entities.ContainsKey(character.EntityId));
        Assert.Same(player, shard.Clients[player.SocketId]);
    }

    [Fact]
    public void ExitZoneAck_AfterSameShardRegistration_DoesNotRemoveReenteredCharacter()
    {
        using var shard = new FakeShard();
        var (player, character) = CreatePlayer(shard);
        NetworkPlayer.BeginExitZone(player);
        Assert.False(shard.Entities.ContainsKey(character.EntityId));

        // Same-zone reentry reuses both shard and character identity. A captured source
        // shard alone cannot distinguish this registration from the previous one.
        shard.Entities[character.EntityId] = character;
        player.ExitZoneAck();
        player.ExitZoneAck();

        Assert.Same(character, shard.Entities[character.EntityId]);
    }
}

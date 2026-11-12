using System.Net;
using System.Numerics;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Physics;
using GameServer.StaticDB.Records.customdata;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Lifecycle;

[Collection("StaticDB")]
public class InitialSpawnRespawnBoundaryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InitialSpawnPreservesSavedPointButDeathRespawnUsesZonePoint(bool initial)
    {
        GameServer.Test.DataUtils.Init();
        using var shard = new FakeShard();
        shard.Physics = new PhysicsEngine(new PhysicsEngineSettings { ZoneId = 448, LoadMapsCollision = false }, shard.EventBus);
        var player = new NetworkPlayer(new IPEndPoint(IPAddress.Loopback, 21346), 8, shard.Logger);
        player.Init(shard);
        var character = new CharacterEntity(shard, 0x123500);
        typeof(NetworkPlayer).GetProperty(nameof(NetworkPlayer.CharacterEntity))!.SetValue(player, character);
        character.SetControllingPlayer(player);
        player.Inventory = new CharacterInventory(shard, player, character);
        var zonePoint = new Vector3(-380, -428, 428.5f);
        var savedPoint = new Vector3(-360, -410, 430);
        var zone = new Zone { ID = 448 };
        typeof(Zone).GetProperty(nameof(Zone.POIs))!.SetValue(zone, new System.Collections.Generic.Dictionary<string, Vector3> { ["spawn"] = zonePoint });
        typeof(NetworkPlayer).GetProperty(nameof(NetworkPlayer.CurrentZone))!.SetValue(player, zone);
        player.CurrentSpawnPoint = new SpawnPoint { Position = savedPoint };
        character.SetPosition(new Vector3(100, 100, 500));
        character.Alive = false;
        character.SetPermissionFlag(AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.jetpack, false);

        if (initial)
            player.InitializeSpawn();
        else
            player.Respawn();

        Assert.Equal(initial ? savedPoint : zonePoint, character.Position);
        Assert.True(character.Alive);
        Assert.True(player.SequencedMessages.Count > 0);
    }
}

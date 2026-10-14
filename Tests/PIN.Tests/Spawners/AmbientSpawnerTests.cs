using System.Numerics;
using System.Threading;
using GameServer.Entities.Character;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.Spawners;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Spawners;

public class AmbientSpawnerTests
{
    [Fact]
    public void AmbientSpawner_InitializesAndRespawnsOnDeath()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        shard.Clients[1] = player;
        var spawnerService = new AmbientSpawnerService(shard, shard.EventBus);
        shard.Spawners = spawnerService;

        var spawnPoint = new AmbientSpawnPoint
        {
            MonsterTypeId = 2342,
            Position = new Vector3(100, 200, 50),
            RespawnDelaySeconds = 10f,
            CampName = "Test Aranha Camp",
        };

        spawnerService.RegisterSpawnPoint(spawnPoint);
        spawnerService.SpawnInitialEntities();

        // 1. Initial entity spawned
        Assert.NotEqual(0UL, spawnPoint.CurrentEntityId);
        Assert.False(spawnPoint.PendingRespawn);

        var spawnedChar = new CharacterEntity(shard, spawnPoint.CurrentEntityId);
        shard.Entities[spawnPoint.CurrentEntityId] = spawnedChar;

        // 2. Mob dies -> Event fired -> Respawn scheduled
        shard.EventBus.Publish(new CharacterDiedEvent(spawnedChar));
        shard.EventBus.Flush();

        Assert.True(spawnPoint.PendingRespawn);
        Assert.True(spawnPoint.RespawnAtTimeLong > shard.CurrentTimeLong);

        // 3. Tick before respawn time -> does NOT respawn yet
        spawnerService.Tick(100, shard.CurrentTimeLong + 5000, CancellationToken.None);
        Assert.True(spawnPoint.PendingRespawn);

        // 4. Tick after respawn time -> Respawns!
        spawnerService.Tick(100, spawnPoint.RespawnAtTimeLong + 100, CancellationToken.None);
        Assert.False(spawnPoint.PendingRespawn);
    }
}

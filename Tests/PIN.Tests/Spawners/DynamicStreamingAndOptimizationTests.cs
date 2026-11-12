using System.Numerics;
using System.Threading;
using AeroMessages.GSS.Character;
using GameServer.Entities.Character;
using GameServer.Systems.Aptitude;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.Spawners;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Spawners;

public class DynamicStreamingAndOptimizationTests
{
    [Fact]
    public void BaseEntity_DefaultScopeRange_Is380m()
    {
        var shard = new FakeShard();
        var entity = new CharacterEntity(shard, 12345);
        Assert.Equal(380f, entity.GetScopeRange());
    }

    [Fact]
    public void DynamicStreaming_SpawnsAt380m_AndDespawnsAt480m_UnlessInCombat()
    {
        var shard = new FakeShard();
        var spawner = new AmbientSpawnerService(shard, shard.EventBus);
        shard.Spawners = spawner;
        spawner.DynamicStreamingEnabled = true;

        var spawnPos = new Vector3(100f, 100f, 10f);
        var spawnPoint = new AmbientSpawnPoint
        {
            MonsterTypeId = 528,
            Position = spawnPos,
            RespawnDelaySeconds = 30f,
            CampName = "Dynamic Aranha Camp"
        };
        spawner.RegisterSpawnPoint(spawnPoint);

        // 1. Player is at 600m distance (> 380m activation range) -> Should NOT spawn
        var player = new TestPlayer(shard);
        var playerChar = new CharacterEntity(shard, shard.GetNextGuid());
        playerChar.SetPosition(new Vector3(700f, 100f, 10f)); // 600m away
        playerChar.SetCharacterState(CharacterStateData.CharacterStatus.Living, 1000);
        player.CharacterEntity = playerChar;
        player.Status = GameServer.IPlayer.PlayerStatus.Playing;
        shard.Clients[1] = player;
        shard.Entities[playerChar.EntityId] = playerChar;

        spawner.Tick(100, 1000, CancellationToken.None);
        Assert.Equal(0UL, spawnPoint.CurrentEntityId);

        // 2. Player moves to 250m distance (<= 380m activation range) -> Should spawn!
        playerChar.SetPosition(new Vector3(350f, 100f, 10f)); // 250m away
        spawner.Tick(100, 1600, CancellationToken.None);
        Assert.NotEqual(0UL, spawnPoint.CurrentEntityId);

        var spawnedEntityId = spawnPoint.CurrentEntityId;
        Assert.True(shard.Entities.TryGetValue(spawnedEntityId, out var spawnedEntity));
        var mobChar = Assert.IsType<CharacterEntity>(spawnedEntity);

        // 3. Player moves to 550m distance (> 480m despawn range) and mob is NOT in combat -> Despawns!
        playerChar.SetPosition(new Vector3(650f, 100f, 10f)); // 550m away
        spawner.Tick(100, 2200, CancellationToken.None);

        Assert.Equal(0UL, spawnPoint.CurrentEntityId);
        Assert.False(shard.Entities.ContainsKey(spawnedEntityId));

        // 4. Player returns within 380m -> Respawn occurs immediately (no delay since mob was despawned cleanly)
        playerChar.SetPosition(new Vector3(300f, 100f, 10f)); // 200m away
        spawner.Tick(100, 2800, CancellationToken.None);
        Assert.NotEqual(0UL, spawnPoint.CurrentEntityId);
        var reSpawnedId = spawnPoint.CurrentEntityId;
        var reMob = Assert.IsType<CharacterEntity>(shard.Entities[reSpawnedId]);

        // 5. If mob takes damage (in combat), it does NOT despawn even when player is > 480m
        reMob.SetCurrentHealth(reMob.MaxHealth.Value - 100);
        playerChar.SetPosition(new Vector3(700f, 100f, 10f)); // 600m away
        spawner.Tick(100, 3400, CancellationToken.None);

        Assert.Equal(reSpawnedId, spawnPoint.CurrentEntityId);
        Assert.True(shard.Entities.ContainsKey(reSpawnedId));

        // A wound alone must not retain a mob after the last client leaves.
        shard.Clients.Clear();
        spawner.Tick(100, 4000, CancellationToken.None);
        Assert.Equal(0UL, spawnPoint.CurrentEntityId);
        Assert.False(shard.Entities.ContainsKey(reSpawnedId));
        Assert.False(spawnPoint.PendingRespawn);
    }

    [Fact]
    public void SpatialSeparation_PushesCloseEntitiesApart()
    {
        var shard = new FakeShard();
        var ai = new GameServer.AIEngine(shard);
        shard.AI = ai;

        ulong mob1Id = 111100;
        ulong mob2Id = 111200;

        var mob1 = new CharacterEntity(shard, mob1Id);
        mob1.SetPosition(new Vector3(50f, 50f, 10f));
        mob1.SetCharacterState(CharacterStateData.CharacterStatus.Living, 1000);
        shard.Entities[mob1Id] = mob1;

        var mob2 = new CharacterEntity(shard, mob2Id);
        mob2.SetPosition(new Vector3(50.2f, 50f, 10f)); // 0.2m away -> overlapping!
        mob2.SetCharacterState(CharacterStateData.CharacterStatus.Living, 1000);
        shard.Entities[mob2Id] = mob2;

        float initialDist = Vector3.Distance(mob1.Position, mob2.Position);
        Assert.True(initialDist < 0.3f);

        // Run AI think tick
        ai.Tick(0.2, 1000, CancellationToken.None);

        float finalDist = Vector3.Distance(mob1.Position, mob2.Position);
        Assert.True(finalDist > initialDist, $"Expected separation to push mobs apart. Initial: {initialDist}, Final: {finalDist}");
    }
}

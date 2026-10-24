using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using GameServer;
using GameServer.Entities.Character;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Performance;

public class PlayerLoadingOptimizationTests
{
    [Fact]
    public void ScopeIn_WhenCalledTwice_DoesNotDuplicateKeyframes()
    {
        var shard = new FakeShard { ZoneId = 99999 };
        var entityMan = shard.EntityMan;
        var player = new TestPlayer(shard);
        shard.Clients[(uint)player.PlayerId] = player;

        var character = new CharacterEntity(shard, 5001);
        player.CharacterEntity = character;
        character.Player = player;

        entityMan.Add(character.EntityId, character);

        // Player should already be scoped in from Add -> OnAddedEntity
        Assert.True(entityMan.HasScopedInEntity(character.EntityId, player));
        Assert.Equal(1, entityMan.GetNumberOfScopedEntities(player));

        // Subsequent explicit call to ScopeIn should be a safe no-op (deduplicated)
        entityMan.ScopeIn(player, character);
        Assert.Equal(1, entityMan.GetNumberOfScopedEntities(player));
    }

    [Fact]
    public void ScopeOut_WhenEntityDoesNotExist_DoesNotThrow()
    {
        var shard = new FakeShard { ZoneId = 99999 };
        var entityMan = shard.EntityMan;
        var player = new TestPlayer(shard);
        var dummyCharacter = new CharacterEntity(shard, 9999);

        // ScopeOut on un-added entity must not throw KeyNotFoundException
        var exception = Record.Exception(() => entityMan.ScopeOut(player, dummyCharacter));
        Assert.Null(exception);
    }

    [Fact]
    public void ScopeOut_WhenPlayerNotScopedIn_DoesNotThrow()
    {
        var shard = new FakeShard { ZoneId = 99999 };
        var entityMan = shard.EntityMan;
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 5002);

        entityMan.Add(character.EntityId, character);

        // Player is not scoped in to this character
        Assert.False(entityMan.HasScopedInEntity(character.EntityId, player));

        // ScopeOut should safely do nothing
        var exception = Record.Exception(() => entityMan.ScopeOut(player, character));
        Assert.Null(exception);
    }

    [Fact]
    public void OnPlayerJoin_LocalPlayerScopedSynchronously_AmbientEntitiesRateLimited()
    {
        var shard = new FakeShard { ZoneId = 99999 };
        var entityMan = shard.EntityMan;

        // Add 25 ambient characters
        for (ulong i = 1; i <= 25; i++)
        {
            var ambient = new CharacterEntity(shard, 1000 + i);
            ambient.SetPosition(Vector3.Zero);
            entityMan.Add(ambient.EntityId, ambient);
        }

        var player = new TestPlayer(shard);
        shard.Clients[(uint)player.PlayerId] = player;

        var playerChar = new CharacterEntity(shard, 9001);
        playerChar.SetPosition(Vector3.Zero);
        player.CharacterEntity = playerChar;
        playerChar.Player = player;
        entityMan.Add(playerChar.EntityId, playerChar);

        // Before OnPlayerJoin, local character is scoped in
        Assert.True(entityMan.HasScopedInEntity(playerChar.EntityId, player));

        entityMan.OnPlayerJoin(player);

        // Local player character is scoped in immediately
        Assert.True(entityMan.HasScopedInEntity(playerChar.EntityId, player));

        // Ambient entities are queued (25 ambient entities), not all scoped in at once
        // Tick 1 (process max 10)
        entityMan.Tick(0.02, 100, CancellationToken.None);
        int scopedCountTick1 = entityMan.GetNumberOfScopedEntities(player);
        Assert.Equal(11, scopedCountTick1); // 1 local player + 10 ambient

        // Tick 2 (process next 10)
        entityMan.Tick(0.02, 200, CancellationToken.None);
        int scopedCountTick2 = entityMan.GetNumberOfScopedEntities(player);
        Assert.Equal(21, scopedCountTick2); // 1 local player + 20 ambient

        // Tick 3 (process remaining 5)
        entityMan.Tick(0.02, 300, CancellationToken.None);
        int scopedCountTick3 = entityMan.GetNumberOfScopedEntities(player);
        Assert.Equal(26, scopedCountTick3); // 1 local + 25 ambient
    }
}

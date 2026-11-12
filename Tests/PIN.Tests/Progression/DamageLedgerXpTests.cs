using System;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.NpcDeath;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Progression;

[Collection("StaticDB")]
public sealed class DamageLedgerXpTests
{
    [Fact]
    public void RepeatedOwnerAndDeployableDamage_DoesNotWrapBeforeXpDistribution()
    {
        using var tables = new SdbTableGuard();
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var owner = new CharacterEntity(shard, 10001, null) { Player = player };
        player.CharacterEntity = owner;
        shard.Entities[owner.EntityId] = owner;
        var playerB = new TestPlayer(shard);
        var other = new CharacterEntity(shard, 10002, null) { Player = playerB };
        playerB.CharacterEntity = other;
        shard.Entities[other.EntityId] = other;
        var deployable = new DeployableEntity(shard, 10003, 0, 0, owner);
        var npc = new CharacterEntity(shard, 50001, null) { LastAttacker = owner };
        npc.SetMaxHealth(1000, true);

        npc.RecordDamageContributor(owner, uint.MaxValue);
        npc.RecordDamageContributor(deployable, uint.MaxValue);
        npc.RecordDamageContributor(other, uint.MaxValue);

        Assert.Equal(2L * uint.MaxValue, npc.DamageContributors[owner.EntityId]);
        new NpcDeathService(shard, shard.EventBus, new StandardNpcDeathRules());
        shard.EventBus.Publish(new CharacterDiedEvent(npc));
        Assert.Equal(40u, owner.ProgressionXp);
        Assert.Equal(20u, other.ProgressionXp);
    }
}

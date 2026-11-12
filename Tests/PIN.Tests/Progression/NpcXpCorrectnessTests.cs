using System;
using System.Collections.Generic;
using System.Reflection;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.NpcDeath;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Progression;

[Collection("StaticDB")]
public sealed class NpcXpCorrectnessTests : IDisposable
{
    private readonly SdbTableGuard _tables = new();
    private readonly FakeShard _shard = new();

    public void Dispose()
    {
        _shard.Dispose();
        _tables.Dispose();
    }

    [Theory]
    [InlineData(1u, false)]
    [InlineData(1u, true)]
    [InlineData(20u, false)]
    [InlineData(20u, true)]
    public void ExplicitZeroXpReward_DoesNotBecomeFallbackOrMinimumAssistXp(uint level, bool contributors)
    {
        SDBInterface.SetMonstersForTesting(new Dictionary<uint, Monster>
        {
            [900001] = new() { Id = 900001, XprewardType = 900002 },
        });
        var xpField = typeof(SDBInterface).GetField("_xpRewardTypes", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(xpField);
        xpField.SetValue(null, new Dictionary<uint, XPRewardType>
        {
            [900002] = new() { Id = 900002, BaseXp = 0 },
        });
        var killer = Player(10001);
        var npc = new CharacterEntity(_shard, 50001, null)
        {
            TypeId = 900001,
            CurrentLevel = level,
            LastAttacker = killer,
        };
        if (contributors)
        {
            npc.DamageContributors[killer.EntityId] = 100;
        }

        new NpcDeathService(_shard, _shard.EventBus, new StandardNpcDeathRules());
        _shard.EventBus.Publish(new CharacterDiedEvent(npc));
        Assert.Equal(0u, killer.ProgressionXp);
    }

    [Fact]
    public void OwnerAndDeployableDamageBeyondUintMax_PreservesProportionalXp()
    {
        var owner = Player(10001);
        var other = Player(10002);
        var deployable = new DeployableEntity(_shard, 10003, 0, 0, owner);
        _shard.Entities[deployable.EntityId] = deployable;
        var npc = new CharacterEntity(_shard, 50001, null) { LastAttacker = owner };
        npc.SetMaxHealth(1000, true);
        npc.DamageContributors[owner.EntityId] = uint.MaxValue;
        npc.DamageContributors[deployable.EntityId] = uint.MaxValue;
        npc.DamageContributors[other.EntityId] = uint.MaxValue;

        new NpcDeathService(_shard, _shard.EventBus, new StandardNpcDeathRules());
        _shard.EventBus.Publish(new CharacterDiedEvent(npc));

        Assert.Equal(40u, owner.ProgressionXp);
        Assert.Equal(20u, other.ProgressionXp);
    }

    private CharacterEntity Player(ulong id)
    {
        var player = new TestPlayer(_shard);
        var character = new CharacterEntity(_shard, id, null) { Player = player };
        player.CharacterEntity = character;
        _shard.Entities[id] = character;
        return character;
    }
}

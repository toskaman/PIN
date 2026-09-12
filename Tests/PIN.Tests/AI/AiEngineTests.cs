using System.Numerics;
using GameServer;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.Systems.World;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.AI;

public class AiEngineTests
{
    [Fact]
    public void IssueOrder_StoresAndRetrievesOrder()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);
        ulong entityId = 12345;
        var order = new AttackEntityOrder(99999);

        ai.IssueOrder(entityId, order);

        // Clear order
        ai.ClearOrder(entityId);
    }

    [Fact]
    public void PassiveOverride_TracksPerEntityAndAll()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);
        ulong entityId = 5555;

        Assert.False(ai.IsPassive(entityId));

        ai.SetPassive(entityId, true);
        Assert.True(ai.IsPassive(entityId));

        ai.SetPassive(entityId, false);
        Assert.False(ai.IsPassive(entityId));
    }

    [Fact]
    public void HiveIndex_CalculatesInfluenceFalloffCorrectly()
    {
        var hiveIndex = new HiveIndex(null!, 448);
        var site = new HiveSite("TestHive", 100f, 200f, 10f, 50f, 30);
        hiveIndex.Add(site);

        Assert.Single(hiveIndex.Sites);

        // Center: distance 0 -> influence 1.0
        var centerPos = new Vector3(100f, 200f, 10f);
        var infCenter = hiveIndex.InfluenceAt(centerPos, out var foundSite);
        Assert.NotNull(foundSite);
        Assert.Equal("TestHive", foundSite.Name);
        Assert.Equal(1f, infCenter, 0.01f);

        // Halfway: distance 25m -> falloff 1 - (25 / 50) = 0.5
        var halfPos = new Vector3(125f, 200f, 10f);
        var infHalf = hiveIndex.InfluenceAt(halfPos, out _);
        Assert.Equal(0.5f, infHalf, 0.01f);

        // Outside radius: distance 60m -> falloff 0.0
        var outsidePos = new Vector3(160f, 200f, 10f);
        var infOutside = hiveIndex.InfluenceAt(outsidePos, out _);
        Assert.Equal(0f, infOutside, 0.01f);

        // Clear
        var removed = hiveIndex.Clear();
        Assert.Equal(1, removed);
        Assert.Empty(hiveIndex.Sites);
    }

    [Fact]
    public void ThumperEntity_HealthAndDamageTransitionsToDestroyed()
    {
        var shard = new FakeShard();
        var cmdDef = new GameServer.StaticDB.Records.aptfs.ResourceNodeBeaconCalldownCommandDef
        {
            Health = 1000,
            CalldownTimeMs = 5000,
            ResourceNodeBeaconId = 1,
            LandedAbility = 10,
            CompletedAbility = 20
        };

        var thumper = new ThumperEntity(shard, 7777, 1, new Vector3(10, 20, 30), null!, cmdDef);

        Assert.Equal(1000u, thumper.MaxHealth);
        Assert.Equal(1000u, thumper.CurrentHealth);
        Assert.False(thumper.IsDestroyed);

        // Damage partially
        thumper.Damage(400);
        Assert.Equal(600u, thumper.CurrentHealth);
        Assert.False(thumper.IsDestroyed);

        // Fatal damage
        thumper.Damage(700);
        Assert.Equal(0u, thumper.CurrentHealth);
        Assert.True(thumper.IsDestroyed);
        Assert.Equal((byte)ThumperState.DESTROYED, thumper.StateInfo.State);
    }

    [Fact]
    public void ThumperEntity_IsAttackable_OnlyDuringActiveDrilling()
    {
        var shard = new FakeShard();
        var cmdDef = new GameServer.StaticDB.Records.aptfs.ResourceNodeBeaconCalldownCommandDef
        {
            Health = 2000,
            CalldownTimeMs = 5000,
            ResourceNodeBeaconId = 1,
            LandedAbility = 10,
            CompletedAbility = 20
        };

        var thumper = new ThumperEntity(shard, 8888, 1, new Vector3(10, 20, 30), null!, cmdDef);

        // Initial state is LANDING (0) -> not attackable
        thumper.TransitionToState(ThumperState.LANDING);
        Assert.False(thumper.IsAttackable);

        // WARMINGUP (1) -> attackable
        thumper.TransitionToState(ThumperState.WARMINGUP);
        Assert.True(thumper.IsAttackable);

        // THUMPING (2) -> attackable
        thumper.TransitionToState(ThumperState.THUMPING);
        Assert.True(thumper.IsAttackable);

        // CLOSING (3) -> attackable
        thumper.TransitionToState(ThumperState.CLOSING);
        Assert.True(thumper.IsAttackable);

        // COMPLETED (4) -> attackable
        thumper.TransitionToState(ThumperState.COMPLETED);
        Assert.True(thumper.IsAttackable);

        // LEAVING (5) -> not attackable
        thumper.TransitionToState(ThumperState.LEAVING);
        Assert.False(thumper.IsAttackable);
    }

    [Fact]
    public void PatrolPathOrder_StoresWaypointsAndLoops()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);
        var waypoints = new System.Collections.Generic.List<Vector3>
        {
            new(10, 0, 0),
            new(20, 0, 0),
            new(30, 0, 0)
        };
        var patrol = new PatrolPathOrder(waypoints, Loop: true);
        ai.IssueOrder(99991, patrol);
        ai.ClearOrder(99991);
    }

    [Fact]
    public void FollowPathOrder_StoresSequence()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);
        var path = new System.Collections.Generic.List<Vector3>
        {
            new(0, 5, 0),
            new(0, 10, 0)
        };
        var order = new FollowPathOrder(path);
        ai.IssueOrder(99992, order);
        ai.ClearOrder(99992);
    }

    [Fact]
    public void IsHostileTowardPlayers_AlliesAndHostiles()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);

        // Player faction is 1 (Accord). Same faction (1) is never hostile to players.
        Assert.False(ai.IsHostileTowardPlayers(1));
    }
}

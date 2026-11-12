using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using GameServer.Entities.Character;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

// Headless server lifecycle checks. These do not certify authored population or retail placement.
[Collection("StaticDB")]
public sealed class InstancePatrolPopulationTests : IDisposable
{
    private readonly SdbTableGuard _sdbGuard = new();

    public InstancePatrolPopulationTests()
    {
        Assert.True(Audit.AuditSdb.Available, "The real prod-1962 static database is required for this population check.");
    }

    public static IEnumerable<object[]> PatrolZones()
    {
        var field = typeof(EncounterManager).GetField("_dungeonPatrolPoints", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(field);
        var points = Assert.IsType<Dictionary<uint, Vector3[]>>(field.GetValue(null));
        return points.Keys.OrderBy(id => id).Select(id => new object[] { id });
    }

    public void Dispose() => _sdbGuard.Dispose();

    [Theory]
    [MemberData(nameof(PatrolZones))]
    public void RepeatedActivationOfLiveInstanceDoesNotAddNpcPopulation(uint zoneId)
    {
        using var shard = CreateShard(zoneId);
        shard.EncounterMan.SpawnInstanceBossIfNeeded(zoneId);
        var initialIds = shard.Entities.Values.OfType<CharacterEntity>().Select(entity => entity.EntityId).OrderBy(id => id).ToArray();
        Assert.NotEmpty(initialIds);

        shard.EncounterMan.SpawnInstanceBossIfNeeded(zoneId);

        Assert.Equal(initialIds, shard.Entities.Values.OfType<CharacterEntity>().Select(entity => entity.EntityId).OrderBy(id => id).ToArray());
    }

    [Theory]
    [MemberData(nameof(PatrolZones))]
    public void FailedInstanceReplayDoesNotAccumulatePatrols(uint zoneId)
    {
        using var shard = CreateShard(zoneId);
        shard.EncounterMan.SpawnInstanceBossIfNeeded(zoneId);
        var initialPopulation = shard.Entities.Values.OfType<CharacterEntity>().Count();
        Assert.True(initialPopulation > 0);

        if (zoneId == 1163)
        {
            // Jericho uses the repulsor/wave lifecycle, not a Titan encounter.
            var holdout = Assert.Single(shard.Encounters.Values.OfType<HoldoutEncounter>());
            holdout.DamageRepulsor(HoldoutEncounter.RepulsorMaxHealth);
        }
        else
        {
            var first = Assert.Single(shard.Encounters.Values.OfType<TitanBossEncounter>());
            first.OnFailure();
        }

        Assert.Empty(shard.Encounters);
        shard.EncounterMan.SpawnInstanceBossIfNeeded(zoneId);

        Assert.Equal(initialPopulation, shard.Entities.Values.OfType<CharacterEntity>().Count());
    }

    [Theory]
    [InlineData(1100u)]
    [InlineData(1163u)]
    public void FailedInstanceReplayPreservesNpcCreatedByAnotherSystem(uint zoneId)
    {
        using var shard = CreateShard(zoneId);
        shard.EncounterMan.SpawnInstanceBossIfNeeded(zoneId);
        var unrelated = shard.EntityMan.SpawnCharacter(1196, new Vector3(200, 200, 100));

        if (zoneId == 1163)
        {
            var holdout = Assert.Single(shard.Encounters.Values.OfType<HoldoutEncounter>());
            holdout.DamageRepulsor(HoldoutEncounter.RepulsorMaxHealth);
        }
        else
        {
            Assert.Single(shard.Encounters.Values.OfType<TitanBossEncounter>()).OnFailure();
        }

        shard.EncounterMan.SpawnInstanceBossIfNeeded(zoneId);

        Assert.Same(unrelated, shard.Entities[unrelated.EntityId]);
    }

    private static FakeShard CreateShard(uint zoneId)
    {
        var shard = new FakeShard { ZoneId = zoneId };
        shard.Settings.LoadZoneEntities = true;
        shard.EncounterMan = new EncounterManager(shard);
        return shard;
    }
}

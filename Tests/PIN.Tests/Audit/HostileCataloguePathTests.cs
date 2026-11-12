using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameServer.Entities.AreaVisualData;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.Combat;
using GameServer.Systems.Loot;
using GameServer.Systems.NpcDeath;
using PIN.Tests.TestHelpers;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Audit;

[Collection("StaticDB")]
public sealed class HostileCataloguePathTests
{
    private readonly ITestOutputHelper _output;

    public HostileCataloguePathTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(484u, true)]
    [InlineData(584u, true)]
    [InlineData(587u, true)]
    [InlineData(609u, true)]
    [InlineData(4u, false)]
    public void MonsterProjectileDamage_AllowsHostilesAndNeutralWildlife(uint modelId, bool takesDamage)
    {
        Assert.True(AuditSdb.Available);
        using var guard = new SdbTableGuard();
        using var shard = new FakeShard();
        _ = new CombatSim(shard.EventBus, shard.EntityMan, shard.Damage, shard);
        var player = new TestPlayer(shard);
        var source = new CharacterEntity(shard, shard.GetNextGuid(), null) { Player = player };
        player.CharacterEntity = source;
        var target = new CharacterEntity(shard, shard.GetNextGuid(), null);
        var hostility = source.HostilityInfo;
        hostility.FactionId = 1;
        source.SetHostilityInfo(hostility);
        target.LoadMonster(modelId);
        shard.Entities[source.EntityId] = source;
        shard.Entities[target.EntityId] = target;

        int before = target.CurrentHealth + target.CurrentShields;
        shard.EventBus.Publish(new ProjectileHitEvent("", target.EntityId, 10, source.EntityId, false, false));
        int after = target.CurrentHealth + target.CurrentShields;

        Assert.Equal(takesDamage, after < before);
    }

    [Fact]
    public void EveryConfiguredAmbientMonsterAcceptsPlayerProjectileDamage()
    {
        Assert.True(AuditSdb.Available);
        using var guard = new SdbTableGuard();
        using var shard = new FakeShard();
        _ = new CombatSim(shard.EventBus, shard.EntityMan, shard.Damage, shard);

        var player = new TestPlayer(shard);
        var source = new CharacterEntity(shard, shard.GetNextGuid(), null) { Player = player };
        player.CharacterEntity = source;
        var sourceHostility = source.HostilityInfo;
        sourceHostility.FactionId = 1;
        source.SetHostilityInfo(sourceHostility);
        shard.Entities[source.EntityId] = source;

        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        int checkedPoints = 0;
        var checkedModels = new HashSet<uint>();
        foreach (int zoneId in new[] { 162, 448, 1030 })
        {
            string manifestPath = Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", $"spawners_zone{zoneId}.json");
            using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            foreach (var point in manifest.RootElement.EnumerateArray())
            {
                uint modelId = point.GetProperty("MonsterTypeId").GetUInt32();
                string campName = point.TryGetProperty("CampName", out var camp) ? camp.GetString() ?? string.Empty : string.Empty;
                var target = new CharacterEntity(shard, shard.GetNextGuid(), null);
                target.LoadMonster(modelId);
                shard.Entities[target.EntityId] = target;

                int before = target.CurrentHealth + target.CurrentShields;
                shard.EventBus.Publish(new ProjectileHitEvent("ambient audit", target.EntityId, 10, source.EntityId, false, false));
                int after = target.CurrentHealth + target.CurrentShields;
                Assert.True(after < before, $"Player damage was blocked for zone {zoneId}, model {modelId}, camp '{campName}'.");

                checkedPoints++;
                checkedModels.Add(modelId);
                shard.Entities.Remove(target.EntityId);
            }
        }

        Assert.Equal(399, checkedPoints);
        Assert.Equal(46, checkedModels.Count);
    }

    [Fact]
    public void PlayerProjectileStillCannotDamageSameFactionPlayer()
    {
        Assert.True(AuditSdb.Available);
        using var guard = new SdbTableGuard();
        using var shard = new FakeShard();
        _ = new CombatSim(shard.EventBus, shard.EntityMan, shard.Damage, shard);

        var sourcePlayer = new TestPlayer(shard);
        var source = new CharacterEntity(shard, shard.GetNextGuid(), null) { Player = sourcePlayer };
        sourcePlayer.CharacterEntity = source;
        var sourceHostility = source.HostilityInfo;
        sourceHostility.FactionId = 1;
        source.SetHostilityInfo(sourceHostility);

        var targetPlayer = new TestPlayer(shard);
        var target = new CharacterEntity(shard, shard.GetNextGuid(), null) { Player = targetPlayer };
        targetPlayer.CharacterEntity = target;
        var targetHostility = target.HostilityInfo;
        targetHostility.FactionId = 1;
        target.SetHostilityInfo(targetHostility);
        shard.Entities[source.EntityId] = source;
        shard.Entities[target.EntityId] = target;

        int before = target.CurrentHealth + target.CurrentShields;
        shard.EventBus.Publish(new ProjectileHitEvent("friendly-fire guard", target.EntityId, 10, source.EntityId, false, false));

        Assert.Equal(before, target.CurrentHealth + target.CurrentShields);
    }

    [Fact]
    public void RetailCatalogue_LoadsAndExercisesHostileDamageAndDeathWithoutInput()
    {
        Assert.True(AuditSdb.Available, "The real prod-1962 SDB is required; a missing file is not a successful audit.");
        using var guard = new SdbTableGuard();
        var monsters = new StaticDBLoader(AuditSdb.Raw).LoadMonster();
        var hostility = new FactionHostility();
        using var shard = new FakeShard();
        shard.Loot = new LootService(shard);
        shard.NpcDeath = new NpcDeathService(shard, shard.EventBus, new StandardNpcDeathRules());
        var player = new TestPlayer(shard);
        var killer = new CharacterEntity(shard, shard.GetNextGuid(), null) { Player = player };
        player.CharacterEntity = killer;
        shard.Entities[killer.EntityId] = killer;
        var deaths = 0;
        shard.EventBus.Subscribe<CharacterDiedEvent>(_ => deaths++);
        var rows = new List<object>();
        var failures = new List<string>();
        var hostileCount = 0;
        var deathCount = 0;
        var blockedCount = 0;

        foreach (var monster in monsters.Values.OrderBy(m => m.Id))
        {
            CharacterEntity? npc = null;
            var name = SDBInterface.GetCharInfo(monster.CharinfoId)?.Name ?? string.Empty;
            bool hostile = hostility.IsHostileFaction(1, monster.FactionId);
            string group = FactionHostility.GetFactionGroup(monster.FactionId).ToString();
            uint xpBefore = killer.ProgressionXp;
            uint levelBefore = killer.CurrentLevel;
            uint eliteXpBefore = killer.EliteXp;
            deaths = 0;
            try
            {
                npc = new CharacterEntity(shard, shard.GetNextGuid(), null);
                npc.LoadMonster(monster.Id);
                shard.Entities[npc.EntityId] = npc;
                shard.CharacterLifecycle.OnCharacterCreated(npc);
                Assert.Equal(monster.Id, npc.StaticInfo.CharacterTypeId);
                Assert.True(npc.MaxHealth.Value > 0 && npc.CurrentHealth > 0, "Loaded model must have positive health.");
                int before = npc.CurrentHealth + npc.CurrentShields;
                int after = before;
                if (hostile)
                {
                    hostileCount++;
                    shard.Damage.ApplyDamage(npc, 1, killer);
                    after = npc.CurrentHealth + npc.CurrentShields;
                    Assert.InRange(after, 0, before);
                    if (after == before)
                    {
                        blockedCount++;
                    }

                    shard.Damage.ApplyDamage(npc, npc.MaxHealth.Value + npc.CurrentShields + 1, killer);
                    if (npc.CurrentHealth == 0)
                    {
                        Assert.Equal(1, deaths);
                        deathCount++;
                        shard.CharacterLifecycle.ForceDeath(npc);
                        Assert.Equal(1, deaths);
                    }

                    Assert.True(killer.CurrentLevel >= levelBefore, "A kill cannot reduce the progression level; the XP bar may reset on level-up.");
                }

                rows.Add(new
                {
                    monster.Id, Name = name, monster.FactionId, FactionGroup = group,
                    HostileToPlayerByCurrentPolicy = hostile,
                    ObsoleteName = name.Contains("obsolete", StringComparison.OrdinalIgnoreCase),
                    TechnicalChassisMissing = monster.ChassisId == 0,
                    MaxHealth = npc.MaxHealth.Value, InitialVitals = before, AfterOneDamage = after,
                    FinalHealth = npc.CurrentHealth, DeathEvents = deaths,
                    ProgressionXpBefore = xpBefore, ProgressionXpAfter = killer.ProgressionXp,
                    LevelBefore = levelBefore, LevelAfter = killer.CurrentLevel,
                    EliteXpBefore = eliteXpBefore, EliteXpAfter = killer.EliteXp,
                    LootEntities = shard.Entities.Values.OfType<AreaVisualDataEntity>().Count(),
                    monster.XprewardType, monster.LootTableId, monster.LootTable2Id,
                    Outcome = hostile ? (deaths == 1 ? "damage/death path exercised" : "default damage requires investigation") : "load only; not forced hostile",
                });
            }
            catch (Exception ex)
            {
                failures.Add($"{monster.Id}: {ex.GetType().Name}: {ex.Message}");
                rows.Add(new { monster.Id, Name = name, HostileToPlayerByCurrentPolicy = hostile, Error = ex.ToString() });
            }
            finally
            {
                if (npc != null)
                {
                    shard.CharacterLifecycle.OnCharacterRemoved(npc);
                }

                foreach (var id in shard.Entities.Keys.Where(id => id != killer.EntityId).ToArray())
                {
                    shard.Entities.Remove(id);
                }
            }
        }

        var outputRoot = Environment.GetEnvironmentVariable("PIN_CATALOGUE_AUDIT_OUTPUT")
            ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../research/testing/runs/hostile-catalogue-20261101"));
        Directory.CreateDirectory(outputRoot);
        string artifact = Path.Combine(outputRoot, $"catalogue-{DateTime.UtcNow:yyyyMMddTHHmmss}-{Environment.ProcessId}.json");
        File.WriteAllText(artifact, JsonSerializer.Serialize(new
        {
            Scope = "Server-only current-policy defaults; not physical targeting, natural placement, or retail reward parity",
            Models = monsters.Count, HostileModels = hostileCount, HostileDeaths = deathCount,
            HostileOneDamageBlocked = blockedCount, Errors = failures, Rows = rows,
        }, new JsonSerializerOptions { WriteIndented = true }));
        _output.WriteLine($"Catalogue {monsters.Count}; hostile {hostileCount}; deaths {deathCount}; blocked {blockedCount}; failures {failures.Count}. Evidence: {artifact}");
        Assert.Equal(monsters.Count, rows.Count);
        Assert.True(hostileCount > 0, "Current faction policy must identify hostiles for a meaningful audit.");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.Equal(0, blockedCount);
        Assert.Equal(hostileCount, deathCount);
    }
}

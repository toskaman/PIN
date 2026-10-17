using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using AeroMessages.GSS.Character;
using GameServer.Entities.Character;
using GameServer.Systems.Spawners;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Spawners;

[Collection("StaticDB")]
public class ZoneSpawnersJsonTests
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true, IncludeFields = true };

    [Theory]
    [InlineData(1030, "Dredge Canyon Swarm", 20)]
    [InlineData(162, "Zephyr Lava Chosen", 15)]
    [InlineData(448, "North Beach Aranhas", 40)]
    public void SpawnerJsonFiles_ExistAndDeserializeCleanly(uint zoneId, string expectedCampName, int minSpawners)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "StaticDB", "CustomData", $"spawners_zone{zoneId}.json"),
            Path.Combine("StaticDB", "CustomData", $"spawners_zone{zoneId}.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "UdpHosts", "GameServer", "StaticDB", "CustomData", $"spawners_zone{zoneId}.json"),
            Path.Combine("..", "..", "..", "..", "UdpHosts", "GameServer", "StaticDB", "CustomData", $"spawners_zone{zoneId}.json")
        };

        string? foundPath = null;
        foreach (var p in candidates)
        {
            if (File.Exists(p))
            {
                foundPath = p;
                break;
            }
        }

        Assert.True(foundPath != null, $"spawners_zone{zoneId}.json not found in candidate paths");

        var json = File.ReadAllText(foundPath);
        var spawners = JsonSerializer.Deserialize<AmbientSpawnPoint[]>(json, _jsonOptions);

        Assert.NotNull(spawners);
        Assert.True(spawners.Length >= minSpawners);
        Assert.Contains(spawners, s => s.CampName == expectedCampName);
        Assert.All(spawners, s =>
        {
            Assert.True(s.MonsterTypeId > 0);
            Assert.True(s.RespawnDelaySeconds > 0);
            Assert.False(string.IsNullOrWhiteSpace(s.CampName));
        });
    }

    [Fact]
    public void AmbientSpawnerService_InitializesZone1030_AndPopulatesSpawners()
    {
        var shard = new FakeShard();
        var spawnerService = new AmbientSpawnerService(shard, shard.EventBus);
        shard.Spawners = spawnerService;

        spawnerService.InitializeZoneSpawns(1030);

        Assert.NotEmpty(spawnerService.SpawnPoints);
        Assert.Contains(spawnerService.SpawnPoints, s => s.CampName.Contains("Dredge") || s.CampName.Contains("Sagan"));
    }

    [Fact]
    public void AmbientSpawnerService_InitializesZone162_AndPopulatesSpawners()
    {
        var shard = new FakeShard();
        var spawnerService = new AmbientSpawnerService(shard, shard.EventBus);
        shard.Spawners = spawnerService;

        spawnerService.InitializeZoneSpawns(162);

        Assert.NotEmpty(spawnerService.SpawnPoints);
        Assert.Contains(spawnerService.SpawnPoints, s => s.CampName.Contains("Zephyr") || s.CampName.Contains("Caldera"));
    }

    [Fact]
    public void EntityManager_ActivatesAmbientSpawnsOnNormalZoneStartup()
    {
        using var shard = new FakeShard();
        shard.Spawners = new AmbientSpawnerService(shard, shard.EventBus);

        shard.EntityMan.Tick(0.016, shard.CurrentTimeLong, CancellationToken.None);

        Assert.Equal(293, shard.Spawners.SpawnPoints.Count);
        Assert.Contains(shard.Spawners.SpawnPoints, point => point.CampName == "North Beach Aranhas");
    }

    [Fact]
    public void AmbientSpawnerService_SwitchesZoneCatalogWithoutKeepingOldPoints()
    {
        using var shard = new FakeShard();
        var spawnerService = new AmbientSpawnerService(shard, shard.EventBus);
        shard.Spawners = spawnerService;

        spawnerService.InitializeZoneSpawns(448);
        Assert.Equal(293, spawnerService.SpawnPoints.Count);

        spawnerService.InitializeZoneSpawns(1030);
        Assert.Equal(58, spawnerService.SpawnPoints.Count);
        Assert.Contains(spawnerService.SpawnPoints, point => point.CampName == "Dredge Canyon Swarm");
        Assert.DoesNotContain(spawnerService.SpawnPoints, point => point.CampName == "North Beach Aranhas");

        spawnerService.InitializeZoneSpawns(448);
        Assert.Equal(293, spawnerService.SpawnPoints.Count);
    }

    [Theory]
    [InlineData(448, 293)]
    [InlineData(1030, 58)]
    [InlineData(162, 48)]
    public void AmbientManifest_UsesResolvableCurrentMonsterArchetypes(uint zoneId, int expectedPoints)
    {
        Assert.True(File.Exists(@"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2"), "prod-1962 clientdb.sd2 is required for spawn archetype audit");
        EnsureSDBLoaded();

        using var shard = new FakeShard();
        var spawner = new AmbientSpawnerService(shard, shard.EventBus);
        spawner.InitializeZoneSpawns(zoneId);

        Assert.Equal(expectedPoints, spawner.SpawnPoints.Count);
        Assert.All(spawner.SpawnPoints, point =>
        {
            Assert.NotNull(GameServer.StaticDB.SDBInterface.GetMonster(point.MonsterTypeId));
            Assert.True(float.IsFinite(point.Position.X) && float.IsFinite(point.Position.Y) && float.IsFinite(point.Position.Z));
            Assert.True(float.IsFinite(point.RespawnDelaySeconds) && point.RespawnDelaySeconds > 0);
            Assert.DoesNotContain(point.MonsterTypeId, new uint[] { 588, 2467, 3142 });
        });

        Assert.Equal(expectedPoints, spawner.SpawnPoints
            .Select(point => (point.Position.X, point.Position.Y, point.Position.Z))
            .Distinct().Count());
    }

    [Fact]
    public void AmbientSpawner_AppliesSpawnPointOrientationToLiveEntity()
    {
        EnsureSDBLoaded();
        using var shard = new FakeShard();
        var spawner = new AmbientSpawnerService(shard, shard.EventBus);
        var orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        var point = new AmbientSpawnPoint
        {
            MonsterTypeId = 528,
            Position = new Vector3(100f, 200f, 50f),
            Orientation = orientation,
            CampName = "Orientation regression",
        };

        spawner.RegisterSpawnPoint(point);
        spawner.SpawnInitialEntities();

        Assert.NotEqual(0UL, point.CurrentEntityId);
        var spawned = Assert.IsType<CharacterEntity>(shard.Entities[point.CurrentEntityId]);
        Assert.Equal(orientation, spawned.Orientation);
    }

    [Fact]
    public void AmbientSpawner_EmbeddedFallbackStreamsMobsWhenZoneFileUnavailable()
    {
        EnsureSDBLoaded();
        using var shard = new FakeShard();
        var spawner = new AmbientSpawnerService(shard, shard.EventBus, _ => false);
        shard.Spawners = spawner;
        spawner.InitializeZoneSpawns(448);

        var point = Assert.Single(spawner.SpawnPoints.Where(p => p.CampName == "North Beach Aranhas" && p.MonsterTypeId == 528).Take(1));
        var player = new TestPlayer(shard);
        var playerCharacter = new CharacterEntity(shard, shard.GetNextGuid());
        playerCharacter.SetPosition(point.Position);
        playerCharacter.SetCharacterState(CharacterStateData.CharacterStatus.Living, 1000);
        player.CharacterEntity = playerCharacter;
        player.Status = GameServer.IPlayer.PlayerStatus.Playing;
        shard.Clients[1] = player;
        shard.Entities[playerCharacter.EntityId] = playerCharacter;

        spawner.Tick(0.016, 1000, CancellationToken.None);

        Assert.NotEqual(0UL, point.CurrentEntityId);
        Assert.True(shard.Entities.ContainsKey(point.CurrentEntityId));
    }

    [Theory]
    [InlineData(448, 293)]
    [InlineData(1030, 58)]
    [InlineData(162, 48)]
    public void AmbientSpawner_MissingDiskManifestLoadsCompleteEmbeddedCatalog(uint zoneId, int expectedPoints)
    {
        using var shard = new FakeShard();
        var spawner = new AmbientSpawnerService(shard, shard.EventBus, _ => false);
        spawner.InitializeZoneSpawns(zoneId);

        Assert.Equal(expectedPoints, spawner.SpawnPoints.Count);
        var path = Path.Combine(AppContext.BaseDirectory, "StaticDB", "CustomData", $"spawners_zone{zoneId}.json");
        var canonical = JsonSerializer.Deserialize<AmbientSpawnPoint[]>(File.ReadAllText(path), _jsonOptions);
        Assert.NotNull(canonical);
        Assert.Equal(canonical.Select(point => (point.MonsterTypeId, point.Position, point.Orientation, point.RespawnDelaySeconds, point.CampName)),
            spawner.SpawnPoints.Select(point => (point.MonsterTypeId, point.Position, point.Orientation, point.RespawnDelaySeconds, point.CampName)));
        Assert.DoesNotContain(spawner.SpawnPoints, point =>
            point.MonsterTypeId == 588 || point.MonsterTypeId == 2467 || point.MonsterTypeId == 3142);
    }

    [Theory]
    [InlineData(448)]
    [InlineData(1030)]
    [InlineData(162)]
    public void AmbientSpawner_FailsExplicitlyWhenBothManifestCopiesAreUnavailable(uint zoneId)
    {
        using var shard = new FakeShard();
        var spawner = new AmbientSpawnerService(shard, shard.EventBus, _ => false, _ => false);

        var error = Assert.Throws<InvalidOperationException>(() => spawner.InitializeZoneSpawns(zoneId));
        Assert.Contains($"{zoneId}", error.Message);
        Assert.Empty(spawner.SpawnPoints);
        Assert.Throws<InvalidOperationException>(() => spawner.InitializeZoneSpawns(zoneId));
    }

    [Fact]
    public void AmbientSpawner_FailedZoneTransitionClearsOldMobsAndCanRetry()
    {
        EnsureSDBLoaded();
        using var shard = new FakeShard();
        AmbientSpawnerService? spawner = null;
        spawner = new AmbientSpawnerService(shard, shard.EventBus, zoneId =>
        {
            if (zoneId != 448)
            {
                return false;
            }

            spawner!.RegisterSpawnPoint(new AmbientSpawnPoint
            {
                MonsterTypeId = 528,
                Position = new Vector3(100f, 200f, 50f),
                CampName = "Transition regression",
            });
            return true;
        }, _ => false);

        spawner.InitializeZoneSpawns(448);
        spawner.SpawnInitialEntities();
        var mobId = Assert.Single(spawner.SpawnPoints).CurrentEntityId;
        Assert.True(shard.Entities.ContainsKey(mobId));

        Assert.Throws<InvalidOperationException>(() => spawner.InitializeZoneSpawns(1030));
        Assert.Empty(spawner.SpawnPoints);
        Assert.False(shard.Entities.ContainsKey(mobId));

        spawner.InitializeZoneSpawns(448);
        Assert.Single(spawner.SpawnPoints);
    }

    [Fact]
    public void EntityManager_ReloadsAmbientSpawnsWhenReenteringAnActivatedZone()
    {
        using var shard = new FakeShard();
        shard.Spawners = new AmbientSpawnerService(shard, shard.EventBus);
        shard.EntityMan.Tick(0.016, shard.CurrentTimeLong, CancellationToken.None);
        Assert.Equal(293, shard.Spawners.SpawnPoints.Count);

        shard.ZoneId = 1030;
        shard.EntityMan.ActivateZoneEntities(1030);
        shard.EntityMan.Tick(0.016, shard.CurrentTimeLong + 1, CancellationToken.None);
        Assert.Equal(58, shard.Spawners.SpawnPoints.Count);

        shard.ZoneId = 448;
        shard.EntityMan.ActivateZoneEntities(448);
        shard.EntityMan.Tick(0.016, shard.CurrentTimeLong + 2, CancellationToken.None);
        Assert.Equal(293, shard.Spawners.SpawnPoints.Count);
    }

    [Fact]
    public void InspectAllMonstersInSDB()
    {
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (!File.Exists(sdbPath))
        {
            return;
        }

        var sdb = new FauFau.Formats.StaticDB();
        sdb.Read(sdbPath);
        var loader = new GameServer.StaticDB.StaticDBLoader(sdb);
        var monsters = loader.LoadMonster();
        var charInfos = loader.LoadCharInfo();
        var factions = loader.LoadFaction();

        var lines = new System.Collections.Generic.List<string>();
        lines.Add($"Total Monsters: {monsters.Count}");
        lines.Add($"Total CharInfos: {charInfos.Count}");
        lines.Add($"Total Factions: {factions.Count}");
        lines.Add("----------------------------------------");

        foreach (var kvp in monsters.OrderBy(m => m.Key))
        {
            var m = kvp.Value;
            var charName = charInfos.TryGetValue(m.CharinfoId, out var ci) ? ci.Name : "unknown";
            var factionName = factions.TryGetValue(m.FactionId, out var fac) ? fac.InternalName : $"faction_{m.FactionId}";
            lines.Add($"ID={m.Id} | Name={charName} | Faction={factionName}({m.FactionId}) | Behavior={m.Behavior} | W1={m.Weapon1Id} | W2={m.Weapon2Id} | ScaleTbl={m.ScalingTableId}");
        }

        var outDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "research");
        Directory.CreateDirectory(outDir);
        File.WriteAllLines(Path.Combine(outDir, "monsters_summary.txt"), lines);
    }

    private static readonly object _sdbLock = new();

    private static void EnsureSDBLoaded()
    {
        lock (_sdbLock)
        {
            var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
            if (File.Exists(sdbPath) && GameServer.StaticDB.SDBInterface.GetMonster(528) == null)
            {
                var sdb = new FauFau.Formats.StaticDB();
                sdb.Read(sdbPath);
                GameServer.StaticDB.SDBInterface.Init(sdb);
            }
        }
    }

    [Theory]
    [InlineData(528)]  // Melded Aranha
    [InlineData(1184)] // Crystite Aranha Worker
    [InlineData(2342)] // Aranha
    [InlineData(1198)] // Crystite Aranha Sieger
    [InlineData(347)]  // Thresher Tail Whipper
    [InlineData(390)]  // Sand Thresher
    [InlineData(506)]  // Thresher Spitter
    [InlineData(644)]  // Thresher Charger
    [InlineData(609)]  // Brontodon
    [InlineData(2413)] // Nautilus; replaces obsolete archetype 588 in ambient manifests
    [InlineData(689)]  // Nautilus variant (charinfo 122)
    [InlineData(314)]  // Melded Surger
    [InlineData(2358)] // Hisser; replaces Arch Scorcher 3142 in Hisser camps
    [InlineData(417)]  // Mosquito / Culex
    [InlineData(418)]  // Mosquito / Culex
    [InlineData(602)]  // Melded Mosquito / Culex
    [InlineData(452)]  // Scarab / Giant Beetle
    // Monster 2467 is named Special Kruger the Rampager, not a generic beetle.
    [InlineData(484)]  // Chosen Drone
    [InlineData(543)]  // Chosen Drone
    [InlineData(1196)] // Chosen Fiend
    [InlineData(1304)] // Black Hills Bandit
    [InlineData(2407)] // Tanken Saboteur
    public void VerifyMonsterArchetype_CanBeInstantiated(uint monsterTypeId)
    {
        EnsureSDBLoaded();
        Assert.NotNull(GameServer.StaticDB.SDBInterface.GetMonster(monsterTypeId));

        var shard = new FakeShard();
        var charEntity = new CharacterEntity(shard, shard.GetNextGuid());
        charEntity.LoadMonster(monsterTypeId);
        Assert.Equal(monsterTypeId, charEntity.StaticInfo.CharacterTypeId);
    }

    [Theory]
    [InlineData(448)]
    [InlineData(1030)]
    [InlineData(162)]
    public void Spawners_NeverOverlapOutpostSafeRadii_InAnyZone(uint zoneId)
    {
        var outpostCandidatePaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "StaticDB", "CustomData", "outpost.json"),
            Path.Combine("StaticDB", "CustomData", "outpost.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "UdpHosts", "GameServer", "StaticDB", "CustomData", "outpost.json"),
            Path.Combine("..", "..", "..", "..", "UdpHosts", "GameServer", "StaticDB", "CustomData", "outpost.json")
        };
        string? outpostPath = outpostCandidatePaths.FirstOrDefault(File.Exists);
        Assert.True(outpostPath != null, "outpost.json not found");

        var outposts = JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(outpostPath), _jsonOptions);
        Assert.NotNull(outposts);

        var zoneOutposts = outposts.Where(o => o.GetProperty("zone_id").GetUInt32() == zoneId).ToList();

        var spawnerCandidatePaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "StaticDB", "CustomData", $"spawners_zone{zoneId}.json"),
            Path.Combine("StaticDB", "CustomData", $"spawners_zone{zoneId}.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "UdpHosts", "GameServer", "StaticDB", "CustomData", $"spawners_zone{zoneId}.json"),
            Path.Combine("..", "..", "..", "..", "UdpHosts", "GameServer", "StaticDB", "CustomData", $"spawners_zone{zoneId}.json")
        };
        string? spawnerPath = spawnerCandidatePaths.FirstOrDefault(File.Exists);
        Assert.True(spawnerPath != null, $"spawners_zone{zoneId}.json not found");

        var spawners = JsonSerializer.Deserialize<AmbientSpawnPoint[]>(File.ReadAllText(spawnerPath), _jsonOptions);
        Assert.NotNull(spawners);

        // Round 24 (BUG-0126): "Retail ..." camps are positions the retail server itself streamed (2016-11-15 capture);
        // outpost.json radii are territory radii (300-550 m) and retail camps sit inside them, so they are exempt.
        foreach (var s in spawners.Where(s => !s.CampName.StartsWith("Retail ", StringComparison.Ordinal)))
        {
            foreach (var op in zoneOutposts)
            {
                var pos = op.GetProperty("position");
                float ox = pos.GetProperty("x").GetSingle();
                float oy = pos.GetProperty("y").GetSingle();
                float radius = op.GetProperty("radius").GetSingle();

                float dx = s.Position.X - ox;
                float dy = s.Position.Y - oy;
                float dist = MathF.Sqrt((dx * dx) + (dy * dy));

                Assert.True(dist >= radius, $"Spawner '{s.CampName}' at ({s.Position.X}, {s.Position.Y}) encroaches inside outpost {op.GetProperty("id").GetUInt32()} (dist={dist:F1}m, radius={radius:F1}m)");
            }
        }
    }

    [Fact]
    public void MonsterHealth_ScalesAccurately_AndNotFixedTo19192()
    {
        EnsureSDBLoaded();
        var shard = new FakeShard();
        var charEntity = new CharacterEntity(shard, shard.GetNextGuid());
        charEntity.SetLevel(1);
        charEntity.LoadMonster(528); // Melded Aranha (DifficultyCost 20)

        // Health should definitely not be the old un-initialized 19,192
        Assert.NotEqual(19192, charEntity.MaxHealth.Value);
        Assert.True(charEntity.MaxHealth.Value is >= 50 and <= 1000, $"Expected Level 1 Aranha health between 50 and 1000, got {charEntity.MaxHealth.Value}");
    }

    [Fact]
    public void MonsterHealth_HigherLevel_HasStrictlyGreaterHealth()
    {
        EnsureSDBLoaded();
        var shard = new FakeShard();

        var mobL1 = new CharacterEntity(shard, shard.GetNextGuid());
        mobL1.SetLevel(1);
        mobL1.LoadMonster(1196); // Chosen Trooper

        var mobL20 = new CharacterEntity(shard, shard.GetNextGuid());
        mobL20.SetLevel(20);
        mobL20.LoadMonster(1196); // Chosen Trooper

        var mobL40 = new CharacterEntity(shard, shard.GetNextGuid());
        mobL40.SetLevel(40);
        mobL40.LoadMonster(1196); // Chosen Trooper

        Assert.True(mobL1.MaxHealth.Value < mobL20.MaxHealth.Value, $"L1 HP ({mobL1.MaxHealth.Value}) should be < L20 HP ({mobL20.MaxHealth.Value})");
        Assert.True(mobL20.MaxHealth.Value < mobL40.MaxHealth.Value, $"L20 HP ({mobL20.MaxHealth.Value}) should be < L40 HP ({mobL40.MaxHealth.Value})");
    }
}

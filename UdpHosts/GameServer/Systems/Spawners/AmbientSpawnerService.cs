using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using GameServer.Entities.Character;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.Spawners;

public class AmbientSpawnPoint
{
    public uint MonsterTypeId { get; init; }
    public Vector3 Position { get; init; }
    public Quaternion Orientation { get; init; } = Quaternion.Identity;
    public float RespawnDelaySeconds { get; init; } = 30f;
    public string CampName { get; init; } = string.Empty;
    public ulong CurrentEntityId { get; set; }
    public ulong RespawnAtTimeLong { get; set; }
    public bool PendingRespawn { get; set; }
}

public class AmbientSpawnerService
{
    private static readonly ILogger Logger = Log.ForContext<AmbientSpawnerService>();

    private readonly IShard _shard;
    private readonly List<AmbientSpawnPoint> _spawnPoints = [];
    private readonly ConcurrentDictionary<ulong, AmbientSpawnPoint> _spawnedEntityToPoint = new();
    private bool _initialized;

    public AmbientSpawnerService(IShard shard, IEventBus eventBus)
    {
        _shard = shard;
        eventBus.Subscribe<CharacterDiedEvent>(OnCharacterDied);
    }

    public IReadOnlyList<AmbientSpawnPoint> SpawnPoints => _spawnPoints;

    public void RegisterSpawnPoint(AmbientSpawnPoint spawnPoint)
    {
        _spawnPoints.Add(spawnPoint);
    }

    public void RegisterSpawnPoints(IEnumerable<AmbientSpawnPoint> points)
    {
        foreach (var p in points)
        {
            RegisterSpawnPoint(p);
        }
    }

    public void InitializeZoneSpawns(uint zoneId)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        if (zoneId == 448)
        {
            SetupNewEdenSpawns();
        }

        SpawnInitialEntities();
    }

    public void SpawnInitialEntities()
    {
        _initialized = true;

        foreach (var point in _spawnPoints)
        {
            SpawnEntityForPoint(point);
        }

        Logger.Information("AmbientSpawnerService: Spawned {Count} initial ambient mobs", _spawnPoints.Count);
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        if (!_initialized)
        {
            return;
        }

        foreach (var point in _spawnPoints)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (point.PendingRespawn && currentTime >= point.RespawnAtTimeLong)
            {
                SpawnEntityForPoint(point);
            }
        }
    }

    private void SetupNewEdenSpawns()
    {
        // 1. Copacabana North Beach - Melded Aranha Nest
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 528, Position = new Vector3(210f, 320f, 480f), RespawnDelaySeconds = 30f, CampName = "North Beach Aranhas" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 528, Position = new Vector3(225f, 335f, 478f), RespawnDelaySeconds = 30f, CampName = "North Beach Aranhas" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 2342, Position = new Vector3(195f, 310f, 482f), RespawnDelaySeconds = 25f, CampName = "North Beach Aranhas" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 2342, Position = new Vector3(240f, 350f, 476f), RespawnDelaySeconds = 25f, CampName = "North Beach Aranhas" });

        // 2. Copacabana East Dunes / Coast - Aranha Swarm
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 2342, Position = new Vector3(260f, 200f, 475f), RespawnDelaySeconds = 30f, CampName = "East Dunes Swarm" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 2342, Position = new Vector3(275f, 220f, 473f), RespawnDelaySeconds = 30f, CampName = "East Dunes Swarm" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 528, Position = new Vector3(290f, 190f, 470f), RespawnDelaySeconds = 35f, CampName = "East Dunes Swarm" });

        // 3. Copacabana South Ridge - Chosen Incursion Patrol
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 1196, Position = new Vector3(140f, 130f, 502f), RespawnDelaySeconds = 40f, CampName = "South Ridge Chosen" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 1196, Position = new Vector3(155f, 115f, 505f), RespawnDelaySeconds = 40f, CampName = "South Ridge Chosen" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 1196, Position = new Vector3(125f, 140f, 500f), RespawnDelaySeconds = 40f, CampName = "South Ridge Chosen" });

        // 4. Copacabana West Cliffs - Black Hills Bandits & Tanken
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 1304, Position = new Vector3(80f, 280f, 498f), RespawnDelaySeconds = 35f, CampName = "West Cliffs Bandits" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 2407, Position = new Vector3(65f, 295f, 501f), RespawnDelaySeconds = 35f, CampName = "West Cliffs Bandits" });
        _spawnPoints.Add(new AmbientSpawnPoint { MonsterTypeId = 1304, Position = new Vector3(90f, 310f, 495f), RespawnDelaySeconds = 35f, CampName = "West Cliffs Bandits" });
    }

    private void SpawnEntityForPoint(AmbientSpawnPoint point)
    {
        try
        {
            var character = _shard.EntityMan.SpawnCharacter(point.MonsterTypeId, point.Position);
            if (character != null)
            {
                point.CurrentEntityId = character.EntityId;
                point.PendingRespawn = false;
                _spawnedEntityToPoint[character.EntityId] = point;
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to spawn ambient mob {MonsterTypeId} at {Pos}", point.MonsterTypeId, point.Position);
        }
    }

    private void OnCharacterDied(CharacterDiedEvent evt)
    {
        var character = evt.Target;
        if (character == null)
        {
            return;
        }

        if (_spawnedEntityToPoint.TryRemove(character.EntityId, out var point))
        {
            point.PendingRespawn = true;
            point.RespawnAtTimeLong = _shard.CurrentTimeLong + (ulong)(point.RespawnDelaySeconds * 1000f);
            Logger.Information(
                "Ambient mob {Name} died. Respawn scheduled in {Delay}s for camp {Camp}",
                character,
                point.RespawnDelaySeconds,
                point.CampName);
        }
    }
}

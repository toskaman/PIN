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
    private readonly Func<uint, bool> _zoneSpawnerLoader;
    private readonly Func<uint, bool> _embeddedSpawnerLoader;
    private readonly List<AmbientSpawnPoint> _spawnPoints = [];
    private readonly ConcurrentDictionary<ulong, AmbientSpawnPoint> _spawnedEntityToPoint = new();
    private readonly Dictionary<Vector2, List<AmbientSpawnPoint>> _grid = new();
    private readonly HashSet<Vector2> _activeCells = new();
    private bool _initialized;
    private uint? _activeZoneId;

    public const float CellSize = 500f;

    public AmbientSpawnerService(IShard shard, IEventBus eventBus, Func<uint, bool> zoneSpawnerLoader = null, Func<uint, bool> embeddedSpawnerLoader = null)
    {
        _shard = shard;
        _zoneSpawnerLoader = zoneSpawnerLoader ?? TryLoadZoneSpawnersFromJson;
        _embeddedSpawnerLoader = embeddedSpawnerLoader ?? TryLoadEmbeddedZoneSpawners;
        eventBus.Subscribe<CharacterDiedEvent>(OnCharacterDied);
    }

    public IReadOnlyList<AmbientSpawnPoint> SpawnPoints => _spawnPoints;

    public void RegisterSpawnPoint(AmbientSpawnPoint spawnPoint)
    {
        _spawnPoints.Add(spawnPoint);

        Vector2 cell = new Vector2(MathF.Floor(spawnPoint.Position.X / CellSize), MathF.Floor(spawnPoint.Position.Y / CellSize));
        if (!_grid.TryGetValue(cell, out var list))
        {
            list = new List<AmbientSpawnPoint>();
            _grid[cell] = list;
        }
        list.Add(spawnPoint);

        _initialized = true;
    }

    public void RegisterSpawnPoints(IEnumerable<AmbientSpawnPoint> points)
    {
        foreach (var p in points)
        {
            RegisterSpawnPoint(p);
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = true
    };

    public bool DynamicStreamingEnabled { get; set; } = false;
    public const float ActivationRange = 380f;
    public const float ActivationRangeSq = ActivationRange * ActivationRange;
    public const float DespawnRange = 480f;
    public const float DespawnRangeSq = DespawnRange * DespawnRange;

    private const ulong StreamingCheckIntervalMs = 500;
    private ulong _nextStreamingCheckAt;

    public void InitializeZoneSpawns(uint zoneId)
    {
        if (_initialized && (_activeZoneId == zoneId || _activeZoneId == null))
        {
            return;
        }

        if (_activeZoneId.HasValue)
        {
            // A shard hosts one active zone. Drop its ambient mobs before loading the next
            // zone so overlapping map coordinates cannot retain enemies from the old zone.
            foreach (var entityId in _spawnedEntityToPoint.Keys)
            {
                _shard.EntityMan.Remove(entityId);
            }

            _spawnedEntityToPoint.Clear();
            _spawnPoints.Clear();
            _grid.Clear();
            _activeCells.Clear();
            _nextStreamingCheckAt = 0;
        }

        _activeZoneId = zoneId;
        _initialized = true;
        DynamicStreamingEnabled = true;

        if (!_zoneSpawnerLoader(zoneId) && !_embeddedSpawnerLoader(zoneId))
        {
            if (zoneId is 448 or 1030 or 162)
            {
                _spawnedEntityToPoint.Clear();
                _spawnPoints.Clear();
                _grid.Clear();
                _activeCells.Clear();
                _activeZoneId = null;
                _initialized = false;
                DynamicStreamingEnabled = false;
                throw new InvalidOperationException($"Ambient spawner manifest unavailable for zone {zoneId}; neither disk nor embedded catalog could be loaded.");
            }
        }

        Logger.Information("AmbientSpawnerService: Initialized {Count} spawner points for zone {ZoneId} (Dynamic streaming: {Streaming})", _spawnPoints.Count, zoneId, DynamicStreamingEnabled);
    }

    private bool TryLoadZoneSpawnersFromJson(uint zoneId)
    {
        try
        {
            var fileName = $"spawners_zone{zoneId}.json";
            var candidates = new[]
            {
                System.IO.Path.Combine(System.AppContext.BaseDirectory, "StaticDB", "CustomData", fileName),
                System.IO.Path.Combine("StaticDB", "CustomData", fileName),
                System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "UdpHosts", "GameServer", "StaticDB", "CustomData", fileName)
            };

            foreach (var path in candidates)
            {
                if (System.IO.File.Exists(path))
                {
                    var json = System.IO.File.ReadAllText(path);
                    var points = System.Text.Json.JsonSerializer.Deserialize<List<AmbientSpawnPoint>>(json, _jsonOptions);
                    if (points != null && points.Count > 0)
                    {
                        RegisterSpawnPoints(points);
                        Logger.Information("Loaded {Count} ambient spawners for zone {ZoneId} from {Path}", points.Count, zoneId, path);
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to load spawners JSON for zone {ZoneId}, trying embedded catalog", zoneId);
        }

        return false;
    }

    private bool TryLoadEmbeddedZoneSpawners(uint zoneId)
    {
        var resourceName = $"GameServer.SpawnManifest.spawners_zone{zoneId}.json";
        try
        {
            using var stream = typeof(AmbientSpawnerService).Assembly.GetManifestResourceStream(resourceName);
            if (stream == null)
            {
                return false;
            }

            var points = System.Text.Json.JsonSerializer.Deserialize<List<AmbientSpawnPoint>>(stream, _jsonOptions);
            if (points == null || points.Count == 0)
            {
                return false;
            }

            RegisterSpawnPoints(points);
            Logger.Warning("Loaded {Count} embedded ambient spawners for zone {ZoneId}; disk manifest was unavailable", points.Count, zoneId);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to load embedded spawners for zone {ZoneId}", zoneId);
            return false;
        }
    }

    public void SpawnInitialEntities()
    {
        _initialized = true;
        DynamicStreamingEnabled = false;

        foreach (var point in _spawnPoints)
        {
            SpawnEntityForPoint(point);
        }

        Logger.Information("AmbientSpawnerService: Spawned {Count} initial ambient mobs (Forced legacy mode)", _spawnPoints.Count);
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        if (!_initialized || (_shard.Clients.Count == 0 && (!DynamicStreamingEnabled || _spawnedEntityToPoint.IsEmpty)))
        {
            return;
        }

        if (!DynamicStreamingEnabled)
        {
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

            return;
        }

        // Dynamic streaming path: check proximity to players at 500ms intervals
        if (currentTime < _nextStreamingCheckAt)
        {
            return;
        }

        _nextStreamingCheckAt = currentTime + StreamingCheckIntervalMs;

        var playerPositions = new List<Vector3>();
        if (_shard.Clients.Count > 0)
        {
            foreach (var client in _shard.Clients.Values)
            {
                if ((client.Status == IPlayer.PlayerStatus.Playing || client.Status == IPlayer.PlayerStatus.Loading)
                    && client.CharacterEntity is { IsAlive: true } pc)
                {
                    playerPositions.Add(pc.Position);
                }
            }
        }

        if (playerPositions.Count == 0 && _spawnedEntityToPoint.IsEmpty)
        {
            return;
        }

        foreach (var kvp in _spawnedEntityToPoint)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var point = kvp.Value;
            var mobId = kvp.Key;

            CharacterEntity mob;
            if (!_shard.Entities.TryGetValue(mobId, out var entity)
                || (mob = entity as CharacterEntity) == null
                || !mob.IsAlive)
            {
                _spawnedEntityToPoint.TryRemove(mobId, out _);
                point.CurrentEntityId = 0;
                point.PendingRespawn = true;
                point.RespawnAtTimeLong = currentTime + (ulong)(point.RespawnDelaySeconds * 1000f);
                continue;
            }

            bool nearPlayer = false;
            for (int i = 0; i < playerPositions.Count; i++)
            {
                if (Vector3.DistanceSquared(playerPositions[i], mob.Position) <= DespawnRangeSq
                    || Vector3.DistanceSquared(playerPositions[i], point.Position) <= DespawnRangeSq)
                {
                    nearPlayer = true;
                    break;
                }
            }

            if (!nearPlayer)
            {
                bool inCombat = (_shard.AI?.HasActiveCombatTarget(mobId) == true)
                                || (_shard.Clients.Count > 0 && mob.CurrentHealth < mob.MaxHealth.Value);

                if (!inCombat)
                {
                    _shard.EntityMan.Remove(mobId);
                    _spawnedEntityToPoint.TryRemove(mobId, out _);
                    point.CurrentEntityId = 0;
                    point.PendingRespawn = false;
                }
            }
        }

        _activeCells.Clear();
        foreach (var pos in playerPositions)
        {
            float playerCellX = MathF.Floor(pos.X / CellSize);
            float playerCellY = MathF.Floor(pos.Y / CellSize);

            _activeCells.Add(new Vector2(playerCellX, playerCellY));
            _activeCells.Add(new Vector2(playerCellX - 1, playerCellY));
            _activeCells.Add(new Vector2(playerCellX + 1, playerCellY));
            _activeCells.Add(new Vector2(playerCellX, playerCellY - 1));
            _activeCells.Add(new Vector2(playerCellX, playerCellY + 1));
            _activeCells.Add(new Vector2(playerCellX - 1, playerCellY - 1));
            _activeCells.Add(new Vector2(playerCellX + 1, playerCellY - 1));
            _activeCells.Add(new Vector2(playerCellX - 1, playerCellY + 1));
            _activeCells.Add(new Vector2(playerCellX + 1, playerCellY + 1));
        }

        foreach (var cell in _activeCells)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (!_grid.TryGetValue(cell, out var list))
            {
                continue;
            }

            foreach (var point in list)
            {
                if (point.CurrentEntityId != 0)
                {
                    continue;
                }

                if (point.PendingRespawn && currentTime < point.RespawnAtTimeLong)
                {
                    continue;
                }

                point.PendingRespawn = false;

                bool nearPlayer = false;
                for (int i = 0; i < playerPositions.Count; i++)
                {
                    if (Vector3.DistanceSquared(playerPositions[i], point.Position) <= ActivationRangeSq)
                    {
                        nearPlayer = true;
                        break;
                    }
                }

                if (nearPlayer)
                {
                    SpawnEntityForPoint(point);
                }
            }
        }
    }

    private void SpawnEntityForPoint(AmbientSpawnPoint point)
    {
        try
        {
            var character = _shard.EntityMan.SpawnCharacter(point.MonsterTypeId, point.Position, point.Orientation);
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
            point.CurrentEntityId = 0;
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

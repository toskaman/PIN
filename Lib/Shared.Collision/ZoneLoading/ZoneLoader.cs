using System.Diagnostics;
using System.Linq;
using System.Numerics;
using BepuPhysics;
using BepuUtilities;
using BepuUtilities.Memory;
using Serilog;
using Shared.Collision.Layers;
using Shared.Collision.Zone;

namespace Shared.Collision.ZoneLoading;

public class ZoneLoader
{
    private static readonly ILogger _logger = Log.Logger.ForContext<ZoneLoader>();

    private readonly HashSet<string> _loadedChunkNames = [];
    private readonly object _chunkLoadLock = new();
    private readonly Simulation _simulation;
    private readonly BufferPool _pool;
    private readonly ThreadDispatcher _dispatcher;
    private readonly string _mapsPath;
    private readonly string _cachePath;

    public ZoneLoader(Simulation simulation, BufferPool pool, ThreadDispatcher dispatcher, string mapsPath, string cachePath)
    {
        _simulation = simulation;
        _pool = pool;
        _dispatcher = dispatcher;
        _mapsPath = mapsPath;
        _cachePath = cachePath;
    }

    public long? LastZoneTimestamp { get; private set; }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): reads ONLY the zone file header/layer tree to obtain the
    /// zone's timestamp, without loading, processing or adding any collision chunk to the simulation.
    /// This exists because a runtime zone switch only strictly needs the timestamp (the client
    /// validates the ZoneId/ZoneTimestamp pair in the EnterZone message), whereas a full
    /// <see cref="LoadZone"/> processes every chunk of the zone and can block its caller for tens of
    /// seconds - unacceptable on the game/packet thread that serves a zone transition.
    /// </summary>
    public long? ReadZoneTimestamp(uint zoneId)
    {
        var zoneFilePath = Path.Combine(_mapsPath, $"{zoneId}.zone");

        if (!File.Exists(zoneFilePath))
        {
            _logger.Error("Zone file not found: {Path}", zoneFilePath);
            return null;
        }

        var zone = ZoneFileReader.Read(zoneFilePath);
        LastZoneTimestamp = zone.Timestamp;

        _logger.Information("Zone {ZoneId} ({ZoneName}): timestamp {Timestamp}", zoneId, zone.Name, zone.Timestamp);

        return zone.Timestamp;
    }

    public long? LoadZone(uint zoneId, bool forceReload = false)
    {
        var stopwatch = Stopwatch.StartNew();

        var zoneFilePath = Path.Combine(_mapsPath, $"{zoneId}.zone");

        if (!File.Exists(zoneFilePath))
        {
            _logger.Error("Zone file not found: {Path}", zoneFilePath);
            return null;
        }

        var zone = ZoneFileReader.Read(zoneFilePath);

        if (zone.Root is not ZoneRootLayer rootLayer)
        {
            _logger.Error("Invalid zone root layer for zone {ZoneId}", zoneId);
            return null;
        }

        LastZoneTimestamp = zone.Timestamp;
        var chunkRefs = ChunkOriginCalculator.ExtractChunks(rootLayer, zoneId);

        _logger.Information($"Zone {{ZoneId}} ({{ZoneName}}): References {{Count}} {(chunkRefs.Length == 1 ? "chunk" : "chunks")}", zoneId, zone.Name, chunkRefs.Length);

        foreach (var chunkRef in chunkRefs)
        {
            TryLoadChunk(chunkRef, forceReload, skipMissingFile: false);
        }

        stopwatch.Stop();
        _logger.Information("Zone {ZoneId}: Loaded successfully in {Duration}. Total statics: {Count}", zoneId, stopwatch.Elapsed, _simulation.Statics.Count);

        return zone.Timestamp;
    }

    public int LoadChunksNear(uint zoneId, Vector3 center, float radius, bool forceReload = false)
    {
        var stopwatch = Stopwatch.StartNew();
        var zoneFilePath = Path.Combine(_mapsPath, $"{zoneId}.zone");

        if (!File.Exists(zoneFilePath))
        {
            _logger.Error("Zone file not found: {Path}", zoneFilePath);
            return 0;
        }

        var zone = ZoneFileReader.Read(zoneFilePath);

        if (zone.Root is not ZoneRootLayer rootLayer)
        {
            _logger.Error("Invalid zone root layer for zone {ZoneId}", zoneId);
            return 0;
        }

        LastZoneTimestamp = zone.Timestamp;
        var chunkRefs = ChunkOriginCalculator.ExtractChunks(rootLayer, zoneId);
        var center2D = new Vector2(center.X, center.Y);
        float radiusSq = radius * radius;

        var matchingChunks = chunkRefs.Where(c =>
        {
            float closestX = Math.Clamp(center2D.X, c.Origin.X, c.Origin.X + 512f);
            float closestY = Math.Clamp(center2D.Y, c.Origin.Y, c.Origin.Y + 512f);
            return Vector2.DistanceSquared(center2D, new Vector2(closestX, closestY)) <= radiusSq;
        }).ToList();

        _logger.Information("Loading {Count} localized chunks near {Center} (radius {Radius}m)", matchingChunks.Count, center, radius);

        int loadedCount = 0;
        foreach (var chunkRef in matchingChunks)
        {
            if (TryLoadChunk(chunkRef, forceReload, skipMissingFile: true))
            {
                loadedCount++;
            }
        }

        stopwatch.Stop();
        _logger.Information("Loaded {Count} localized chunks near {Center} in {Duration}. Total statics: {Statics}", loadedCount, center, stopwatch.Elapsed, _simulation.Statics.Count);
        return loadedCount;
    }

    private bool TryLoadChunk(ZoneChunkRef chunkRef, bool forceReload, bool skipMissingFile)
    {
        // Serialize this loader's processing/insertion, not only the HashSet operation.
        // Callers must still keep loading exclusive with simulation ticks and other writers.
        lock (_chunkLoadLock)
        {
            if (_loadedChunkNames.Contains(chunkRef.Name))
            {
                return false;
            }

            var chunkPath = Path.Combine(_mapsPath, "chunks", $"{chunkRef.Name}.gtchunk");
            if (skipMissingFile && !File.Exists(chunkPath))
            {
                return false;
            }

            _logger.Information("Loading collision chunk {ChunkName}", chunkRef.Name);
            var statics = ChunkProcessor.ProcessChunk(chunkPath, _cachePath, _simulation, _pool, _dispatcher, forceReload);
            if (statics.Length == 0)
            {
                return false;
            }

            var addedHandles = new List<StaticHandle>(statics.Length);
            try
            {
                foreach (var staticsItem in statics)
                {
                    var adjusted = staticsItem;
                    adjusted.Pose.Position += chunkRef.Origin;
                    addedHandles.Add(_simulation.Statics.Add(adjusted));
                }
            }
            catch
            {
                // A retry must not duplicate statics inserted before a later insertion failed.
                foreach (var handle in addedHandles)
                {
                    _simulation.Statics.Remove(handle);
                }

                throw;
            }

            // Failed/missing/empty chunks remain eligible for a later retry.
            _loadedChunkNames.Add(chunkRef.Name);
            return true;
        }
    }
}

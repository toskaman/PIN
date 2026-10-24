using System.Diagnostics;
using System.Linq;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuUtilities;
using BepuUtilities.Memory;
using Serilog;
using Shared.Collision.Cache;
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

    // ---- Collision streaming (Round 26): chunks around the players, decoded off the tick thread ----

    private readonly Dictionary<uint, ZoneChunkRef[]> _chunkRefsByZone = [];
    private readonly HashSet<string> _unstreamableChunks = [];

    /// <summary>A cached chunk decoded on a background thread, waiting to be inserted in slices.</summary>
    public sealed class DecodedChunk
    {
        public required uint ZoneId { get; init; }
        public required ZoneChunkRef Ref { get; init; }
        public required (RigidPose Pose, object Shape)[] Items { get; init; }

        /// <summary>Owns every buffer of this chunk's shapes: cleared at once when the chunk is unloaded.</summary>
        public required BufferPool Pool { get; init; }

        public int Inserted { get; set; }
        public List<StaticHandle> Handles { get; } = [];
        public List<TypedIndex> Shapes { get; } = [];
    }

    private readonly Dictionary<string, DecodedChunk> _streamedChunks = [];

    /// <summary>Streamed chunks currently in the simulation.</summary>
    public int StreamedChunkCount
    {
        get
        {
            lock (_chunkLoadLock)
            {
                return _streamedChunks.Count;
            }
        }
    }

    /// <summary>
    /// A streamed chunk that belongs to another zone or whose nearest edge is farther than <paramref name="radius"/>
    /// from every center, or null.
    /// </summary>
    public string? FarStreamedChunk(uint zoneId, IReadOnlyList<Vector3> centers, float radius)
    {
        var radiusSq = radius * radius;
        lock (_chunkLoadLock)
        {
            foreach (var (name, chunk) in _streamedChunks)
            {
                if (chunk.ZoneId != zoneId)
                {
                    return name;
                }

                var c = chunk.Ref;
                bool near = false;
                foreach (var p in centers)
                {
                    var cx = Math.Clamp(p.X, c.Origin.X, c.Origin.X + 512f);
                    var cy = Math.Clamp(p.Y, c.Origin.Y, c.Origin.Y + 512f);
                    if (Vector2.DistanceSquared(new Vector2(p.X, p.Y), new Vector2(cx, cy)) <= radiusSq)
                    {
                        near = true;
                        break;
                    }
                }

                if (!near)
                {
                    return name;
                }
            }
        }

        return null;
    }

    /// <summary>Frees the memory of every streamed chunk after the simulation itself was disposed (shutdown).</summary>
    public void ReleaseStreamedChunks()
    {
        lock (_chunkLoadLock)
        {
            foreach (var chunk in _streamedChunks.Values)
            {
                chunk.Pool.Clear();
            }

            _streamedChunks.Clear();
        }
    }

    /// <summary>Removes a streamed chunk from the simulation and frees its memory. Needs exclusive simulation access.</summary>
    public bool UnloadStreamedChunk(string name)
    {
        lock (_chunkLoadLock)
        {
            if (!_streamedChunks.Remove(name, out var chunk))
            {
                return false;
            }

            foreach (var handle in chunk.Handles)
            {
                _simulation.Statics.Remove(handle);
            }

            foreach (var shape in chunk.Shapes)
            {
                _simulation.Shapes.Remove(shape); // buffers belong to chunk.Pool, freed below
            }

            chunk.Pool.Clear();
            _loadedChunkNames.Remove(name);
            _logger.Information("Collision streaming: chunk {ChunkName} unloaded ({Count} statics, total {Total})", name, chunk.Handles.Count, _simulation.Statics.Count);
            return true;
        }
    }

    /// <summary>Chunk references of a zone, read once from its .zone file.</summary>
    public ZoneChunkRef[] GetChunkRefs(uint zoneId)
    {
        lock (_chunkLoadLock)
        {
            if (_chunkRefsByZone.TryGetValue(zoneId, out var cached))
            {
                return cached;
            }
        }

        ZoneChunkRef[] refs = [];
        var zoneFilePath = Path.Combine(_mapsPath, $"{zoneId}.zone");
        if (File.Exists(zoneFilePath) && ZoneFileReader.Read(zoneFilePath).Root is ZoneRootLayer root)
        {
            refs = ChunkOriginCalculator.ExtractChunks(root, zoneId);
        }

        lock (_chunkLoadLock)
        {
            _chunkRefsByZone[zoneId] = refs;
        }

        return refs;
    }

    /// <summary>
    /// The not-yet-loaded chunk of <paramref name="zoneId"/> closest to any of <paramref name="centers"/> (2D, within
    /// <paramref name="radius"/>), or null. Chunks without a cache file are skipped: building one needs the simulation.
    /// </summary>
    public ZoneChunkRef? NextChunkToStream(uint zoneId, IReadOnlyList<Vector3> centers, float radius)
    {
        var refs = GetChunkRefs(zoneId);
        ZoneChunkRef? best = null;
        var bestSq = radius * radius;
        lock (_chunkLoadLock)
        {
            foreach (var c in refs)
            {
                if (_loadedChunkNames.Contains(c.Name) || _unstreamableChunks.Contains(c.Name))
                {
                    continue;
                }

                foreach (var p in centers)
                {
                    var cx = Math.Clamp(p.X, c.Origin.X, c.Origin.X + 512f);
                    var cy = Math.Clamp(p.Y, c.Origin.Y, c.Origin.Y + 512f);
                    var d = Vector2.DistanceSquared(new Vector2(p.X, p.Y), new Vector2(cx, cy));
                    if (d <= bestSq)
                    {
                        bestSq = d;
                        best = c;
                    }
                }
            }
        }

        return best;
    }

    /// <summary>Source .gtchunk path of a chunk.</summary>
    public string ChunkFilePath(string chunkName) => Path.Combine(_mapsPath, "chunks", $"{chunkName}.gtchunk");

    /// <summary>Collision cache path of a chunk.</summary>
    public string CacheFilePath(string chunkName) => ChunkCache.GetCachePath(_cachePath, chunkName);

    /// <summary>Directory of the chunk caches (for building a missing one).</summary>
    public string CachePath => _cachePath;

    /// <summary>Decodes a chunk from its cache file without touching the simulation (background thread).</summary>
    public DecodedChunk? DecodeForStreaming(uint zoneId, ZoneChunkRef chunkRef)
    {
        var cacheFile = ChunkCache.GetCachePath(_cachePath, chunkRef.Name);
        var privatePool = new BufferPool();
        if (!ChunkCache.TryDecode(privatePool, cacheFile, out var items) || items.Length == 0)
        {
            privatePool.Clear();
            lock (_chunkLoadLock)
            {
                _unstreamableChunks.Add(chunkRef.Name);
            }

            _logger.Information("Collision streaming: chunk {ChunkName} has no usable cache, skipped", chunkRef.Name);
            return null;
        }

        return new DecodedChunk { ZoneId = zoneId, Ref = chunkRef, Items = items, Pool = privatePool };
    }

    /// <summary>
    /// Inserts up to <paramref name="maxStatics"/> more statics of <paramref name="chunk"/>. Returns true once the chunk
    /// is fully in the simulation. Callers must hold exclusive access to the simulation.
    /// </summary>
    public bool InsertSlice(DecodedChunk chunk, int maxStatics)
    {
        lock (_chunkLoadLock)
        {
            if (_loadedChunkNames.Contains(chunk.Ref.Name) && chunk.Inserted == 0)
            {
                chunk.Pool.Clear();
                return true; // loaded meanwhile by a hub/full load
            }

            var end = Math.Min(chunk.Items.Length, chunk.Inserted + maxStatics);
            for (var i = chunk.Inserted; i < end; i++)
            {
                var (pose, shape) = chunk.Items[i];
                pose.Position += chunk.Ref.Origin;
                var shapeIndex = ShapeSerializer.AddDecoded(_simulation, shape);
                chunk.Shapes.Add(shapeIndex);
                chunk.Handles.Add(_simulation.Statics.Add(new StaticDescription(pose, shapeIndex)));
            }

            chunk.Inserted = end;
            if (end < chunk.Items.Length)
            {
                return false;
            }

            _loadedChunkNames.Add(chunk.Ref.Name);
            _streamedChunks[chunk.Ref.Name] = chunk;
            _logger.Information("Collision streaming: chunk {ChunkName} loaded ({Count} statics, total {Total})", chunk.Ref.Name, chunk.Items.Length, _simulation.Statics.Count);
            return true;
        }
    }

}

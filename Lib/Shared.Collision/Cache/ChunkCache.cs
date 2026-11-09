using System.Diagnostics;
using System.Numerics;
using BepuPhysics;
using BepuUtilities;
using BepuUtilities.Memory;
using Serilog;

namespace Shared.Collision.Cache;

public static class ChunkCache
{
    private const int _formatVersion = 4; // Round 26: v2 = degenerate convex pieces as bounding boxes; Round 31: v4 = flat pieces as 5 cm slabs along their plane
    private static readonly byte[] _magic = "PCCK"u8.ToArray();
    private static readonly ILogger _logger = Log.ForContext(typeof(ChunkCache));

    public static string GetCachePath(string cacheDir, string chunkName)
    {
        var dir = Path.Combine(cacheDir, "chunks");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{chunkName}.chunkcache");
    }

    public static void Save(Simulation simulation, BufferPool pool, StaticDescription[] statics, string path)
    {
        var stopwatch = Stopwatch.StartNew();

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
        using var writer = new BinaryWriter(fs);

        writer.Write(_magic);
        writer.Write(_formatVersion);
        writer.Write(statics.Length);

        for (int i = 0; i < statics.Length; i++)
        {
            var stat = statics[i];

            writer.Write(stat.Shape.Type);

            writer.Write(stat.Pose.Position.X);
            writer.Write(stat.Pose.Position.Y);
            writer.Write(stat.Pose.Position.Z);
            writer.Write(stat.Pose.Orientation.X);
            writer.Write(stat.Pose.Orientation.Y);
            writer.Write(stat.Pose.Orientation.Z);
            writer.Write(stat.Pose.Orientation.W);

            ShapeSerializer.WriteShape(simulation, pool, writer, stat.Shape);
        }

        stopwatch.Stop();
        _logger.Information("ChunkCache: Saved {StaticCount} statics to {Path} in {Elapsed}ms", statics.Length, path, stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Reads a cached chunk without touching any simulation. Shapes are allocated from <paramref name="pool"/>, which
    /// must outlive the statics later built from them. Safe on a background thread with a pool used by that thread only.
    /// </summary>
    public static bool TryDecode(BufferPool pool, string path, out (RigidPose Pose, object Shape)[] items)
    {
        items = [];
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var reader = new BinaryReader(fs);
            var magic = reader.ReadBytes(4);
            if (magic.Length < 4 || magic[0] != _magic[0] || magic[1] != _magic[1] || magic[2] != _magic[2] || magic[3] != _magic[3]
                || reader.ReadInt32() != _formatVersion)
            {
                return false;
            }

            var count = reader.ReadInt32();
            var result = new (RigidPose, object)[count];
            for (int i = 0; i < count; i++)
            {
                var shapeTypeId = reader.ReadInt32();
                var pose = new RigidPose
                {
                    Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Orientation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle())
                };
                result[i] = (pose, ShapeSerializer.DecodeShape(pool, reader, shapeTypeId));
            }

            items = result;
            return true;
        }
        catch (Exception e)
        {
            _logger.Error("ChunkCache: Failed to decode {Path}: {Message} ({Type})", path, e.Message, e.GetType().Name);
            return false;
        }
    }

    public static bool TryLoad(Simulation simulation, BufferPool pool, ThreadDispatcher dispatcher, string path, out StaticDescription[] statics)
    {
        statics = [];

        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var stopwatch = Stopwatch.StartNew();

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var reader = new BinaryReader(fs);

            var magic = reader.ReadBytes(4);
            if (magic.Length < 4 || magic[0] != _magic[0] || magic[1] != _magic[1] || magic[2] != _magic[2] || magic[3] != _magic[3])
            {
                _logger.Error("ChunkCache: Invalid magic header.");
                return false;
            }

            var version = reader.ReadInt32();
            if (version != _formatVersion)
            {
                _logger.Information("ChunkCache: Version mismatch (expected {_formatVersion}, got {version}).", _formatVersion, version);
                return false;
            }

            var staticCount = reader.ReadInt32();
            var result = new StaticDescription[staticCount];

            for (int i = 0; i < staticCount; i++)
            {
                var shapeTypeId = reader.ReadInt32();

                var pose = new RigidPose
                {
                    Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Orientation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle())
                };

                var shapeIndex = ShapeSerializer.ReadShape(simulation, pool, dispatcher, reader, shapeTypeId);
                result[i] = new StaticDescription(pose, shapeIndex);
            }

            statics = result;

            stopwatch.Stop();
            _logger.Information("ChunkCache: Loaded {StaticCount} statics from cache in {Elapsed}ms", staticCount, stopwatch.ElapsedMilliseconds);
            return true;
        }
        catch (Exception e)
        {
            _logger.Error("ChunkCache: Failed to load: {Message} ({Type})", e.Message, e.GetType().Name);
            return false;
        }
    }
}

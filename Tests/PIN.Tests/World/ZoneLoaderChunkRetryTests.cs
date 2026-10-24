using System;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuUtilities;
using BepuUtilities.Memory;
using GameServer.Physics;
using Shared.Collision.Cache;
using Shared.Collision.Layers;
using Shared.Collision.ZoneLoading;
using Xunit;

namespace PIN.Tests.World;

public class ZoneLoaderChunkRetryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingChunk_CanBeLoadedAfterItAppears(bool fullZone)
    {
        using var fixture = new ChunkFixture();

        // Full-zone loading reports missing input; localized loading skips it.
        if (fullZone)
        {
            Assert.Throws<FileNotFoundException>(() => fixture.Load(true));
        }
        else
        {
            Assert.Equal(0, fixture.Load(false));
        }

        fixture.WriteCachedBox();
        Assert.Equal(1, fixture.Load(fullZone));
        Assert.Equal(1, fixture.Simulation.Statics.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProcessingFailure_CanBeRetriedWithCorrectedInput(bool fullZone)
    {
        using var fixture = new ChunkFixture();
        File.WriteAllBytes(fixture.ChunkPath, new byte[16]);
        Assert.Throws<InvalidDataException>(() => fixture.Load(fullZone));
        fixture.WriteCachedBox();
        Assert.Equal(1, fixture.Load(fullZone));
        Assert.Equal(1, fixture.Simulation.Statics.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyCollisionResult_DoesNotPreventLaterRetry(bool fullZone)
    {
        using var fixture = new ChunkFixture();
        using (var writer = new BinaryWriter(File.Create(fixture.ChunkPath)))
        {
            GTLayerHeader.WriteHeader(writer, 0x40000, 16);
            writer.Write(1u);
            writer.Write(1L);
            writer.Write(0u); // Valid chunk, no collision LODs.
        }

        Assert.Equal(0, fixture.Load(fullZone));
        fixture.WriteCachedBox();
        Assert.Equal(1, fixture.Load(fullZone));
        Assert.Equal(1, fixture.Simulation.Statics.Count);
    }

    [Fact]
    public void SuccessfulChunk_IsNotInsertedAgainAcrossLoadMethodsOrForceReload()
    {
        using var fixture = new ChunkFixture();
        fixture.WriteCachedBox();
        Assert.Equal(1, fixture.Load(false));
        Assert.Equal(0, fixture.Load(true));
        Assert.Equal(0, fixture.Load(false, forceReload: true));
        Assert.Equal(1, fixture.Simulation.Statics.Count);
    }

    [Fact]
    public void ConcurrentLoads_InsertSuccessfulChunkOnlyOnce()
    {
        using var fixture = new ChunkFixture();
        fixture.WriteCachedBox();
        Parallel.For(0, 8, _ => fixture.Loader.LoadChunksNear(9999, Vector3.Zero, 1));
        Assert.Equal(1, fixture.Simulation.Statics.Count);
    }

    [Fact]
    public void Streaming_DecodesWithoutSimulationThenInsertsInSlicesOnce()
    {
        using var fixture = new ChunkFixture();
        fixture.WriteCachedBox(10);
        var next = fixture.Loader.NextChunkToStream(9999, new[] { new Vector3(100, 100, 0) }, 300);
        Assert.NotNull(next);
        var decoded = fixture.Loader.DecodeForStreaming(9999, next.Value);
        Assert.NotNull(decoded);
        Assert.Equal(0, fixture.Simulation.Statics.Count); // decoding never touches the simulation
        Assert.False(fixture.Loader.InsertSlice(decoded, 4));
        Assert.Equal(4, fixture.Simulation.Statics.Count);
        Assert.False(fixture.Loader.InsertSlice(decoded, 4));
        Assert.True(fixture.Loader.InsertSlice(decoded, 4));
        Assert.Equal(10, fixture.Simulation.Statics.Count);
        Assert.Equal(new Vector3(36, 0, 0), fixture.Simulation.Statics.GetStaticReference(fixture.Simulation.Statics.IndexToHandle[9]).Pose.Position);
        Assert.Null(fixture.Loader.NextChunkToStream(9999, new[] { Vector3.Zero }, 300));
        Assert.Equal(0, fixture.Load(false)); // not inserted again by the hub loader
        Assert.Equal(10, fixture.Simulation.Statics.Count);

        // unloading: nothing near (300 m) keeps it, a far player or another zone drops it, and it can stream back
        Assert.Null(fixture.Loader.FarStreamedChunk(9999, new[] { new Vector3(100, 100, 0) }, 600));
        Assert.Equal("1_0000_0000", fixture.Loader.FarStreamedChunk(9999, new[] { new Vector3(5000, 5000, 0) }, 600));
        Assert.Equal("1_0000_0000", fixture.Loader.FarStreamedChunk(1234, new[] { new Vector3(100, 100, 0) }, 600));
        Assert.True(fixture.Loader.UnloadStreamedChunk("1_0000_0000"));
        Assert.Equal(0, fixture.Simulation.Statics.Count);
        Assert.Equal(0, fixture.Loader.StreamedChunkCount);
        var again = fixture.Loader.DecodeForStreaming(9999, fixture.Loader.NextChunkToStream(9999, new[] { Vector3.Zero }, 300)!.Value);
        Assert.True(fixture.Loader.InsertSlice(again!, 100));
        Assert.Equal(10, fixture.Simulation.Statics.Count);
        fixture.Loader.ReleaseStreamedChunks();
    }

    [Fact]
    public void Streaming_SkipsFarChunksAndChunksWithoutCache()
    {
        using var fixture = new ChunkFixture();
        Assert.Null(fixture.Loader.NextChunkToStream(9999, new[] { new Vector3(2000, 2000, 0) }, 300));
        File.WriteAllBytes(fixture.ChunkPath, new byte[16]); // chunk file but no cache: needs the simulation, not streamable
        var next = fixture.Loader.NextChunkToStream(9999, new[] { Vector3.Zero }, 300);
        Assert.NotNull(next);
        Assert.Null(fixture.Loader.DecodeForStreaming(9999, next.Value));
        Assert.Null(fixture.Loader.NextChunkToStream(9999, new[] { Vector3.Zero }, 300)); // not retried every scan
        Assert.Equal(0, fixture.Simulation.Statics.Count);
    }

    private sealed class PoolScope : IDisposable
    {
        public BufferPool Pool { get; } = new();

        public void Dispose() => Pool.Clear();
    }

    private sealed class ChunkFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "PIN-ZoneLoaderRetry-" + Guid.NewGuid());
        private readonly BufferPool _pool = new();
        private readonly ThreadDispatcher _dispatcher = new(1);
        private readonly string _cachePath;
        public ChunkFixture()
        {
            Directory.CreateDirectory(Path.Combine(_root, "chunks"));
            _cachePath = Path.Combine(_root, "cache");
            ChunkPath = Path.Combine(_root, "chunks", "1_0000_0000.gtchunk");
            Simulation = Simulation.Create(_pool, new NarrowPhaseCallbacks(), new PoseIntegratorCallbacks(Vector3.Zero), new SolveDescription(8, 1));
            Loader = new ZoneLoader(Simulation, _pool, _dispatcher, _root, _cachePath);

            using var writer = new BinaryWriter(File.Create(Path.Combine(_root, "9999.zone")));
            writer.Write(Encoding.ASCII.GetBytes("ZONE"));
            writer.Write(1);
            writer.Write(1234L);
            writer.Write(0); // Empty name.
            GTLayerHeader.WriteHeader(writer, 0x30000, 80);
            GTLayerHeader.WriteHeader(writer, 0x20400, 64);
            GTLayerHeader.WriteHeader(writer, 0x10000, 20);
            writer.Write(1u); // Cube face, single chunk at origin.
            for (int i = 0; i < 4; i++)
            {
                writer.Write(0u);
            }

            GTLayerHeader.WriteHeader(writer, 0x10101, 12);
            for (int i = 0; i < 3; i++)
            {
                writer.Write(0u);
            }
        }

        public Simulation Simulation { get; }

        public ZoneLoader Loader { get; }

        public string ChunkPath { get; }

        public void WriteCachedBox(int count = 1)
        {
            File.WriteAllBytes(ChunkPath, new byte[16]); // Input exists; cache supplies the geometry.
            var shape = Simulation.Shapes.Add(new Box(2, 2, 2));
            var descriptions = new StaticDescription[count];
            for (int i = 0; i < count; i++)
            {
                descriptions[i] = new StaticDescription(new RigidPose(new Vector3(i * 4, 0, 0), Quaternion.Identity), shape);
            }

            ChunkCache.Save(Simulation, _pool, descriptions, ChunkCache.GetCachePath(_cachePath, "1_0000_0000"));
            Simulation.Shapes.Remove(shape);
        }

        public int Load(bool fullZone, bool forceReload = false)
        {
            var before = Simulation.Statics.Count;
            if (!fullZone)
            {
                return Loader.LoadChunksNear(9999, Vector3.Zero, 1, forceReload);
            }

            Assert.Equal(1234L, Loader.LoadZone(9999, forceReload));
            return Simulation.Statics.Count - before;
        }

        public void Dispose()
        {
            Simulation.Dispose();
            _dispatcher.Dispose();
            _pool.Clear();

            // Only this fixture's unique directory, never the shared temporary directory.
            Directory.Delete(_root, recursive: true);
        }
    }
}

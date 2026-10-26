using System.Collections.Generic;
using System.Numerics;
using BepuPhysics;
using BepuUtilities;
using BepuUtilities.Memory;
using GameServer.Physics;
using Shared.Collision.Tagfile;
using Shared.Collision.Tagfile.Models;
using Xunit;

namespace PIN.Tests.World;

// Zone 864 (491 Unearthed): one mesh sub-part with fewer indices than a triangle made Bepu throw
// "Initial leaf capacity must be positive" and the whole tagfile lost its collision.
public class TagfileEmptyMeshSubpartTests
{
    [Fact]
    public void StorageMeshWithAnEmptySubpart_KeepsItsOtherSubparts()
    {
        var pool = new BufferPool();
        var dispatcher = new ThreadDispatcher(1);
        var simulation = Simulation.Create(pool, new NarrowPhaseCallbacks(), new PoseIntegratorCallbacks(Vector3.Zero), new SolveDescription(8, 1));
        try
        {
            var loader = new TagfileLoader(simulation, pool, dispatcher);
            var identity = new[] { Vector4.Zero, new Vector4(0, 0, 0, 1), Vector4.One, Vector4.Zero };
            var shape = new HkpStorageExtendedMeshShape
            {
                Name = "#0002",
                Class = "hkpStorageExtendedMeshShape",
                TrianglesSubparts =
                [
                    new HkpExtendedMeshShapeObject.TrianglesSubpart { IndexStriding = 4, Transform = identity },
                    new HkpExtendedMeshShapeObject.TrianglesSubpart { IndexStriding = 4, Transform = identity },
                ],
                Meshstorage = ["#0010", "#0011"],
            };
            var empty = new HkpStorageExtendedMeshShapeMeshSubpartStorage
            {
                Name = "#0010",
                Vertices = [Vector4.Zero, Vector4.UnitX],
                Indices16 = [0, 1], // fewer indices than one triangle
            };
            var full = new HkpStorageExtendedMeshShapeMeshSubpartStorage
            {
                Name = "#0011",
                Vertices = [Vector4.Zero, Vector4.UnitX, Vector4.UnitY],
                Indices16 = [0, 1, 2, 0],
            };
            ITagfileExternalStorage storage = new TagfileAsset
            {
                TagfileObjects = new Dictionary<string, BaseTagfileObject> { ["#0002"] = shape, ["#0010"] = empty, ["#0011"] = full },
            };

            var statics = loader.ProcessObject(shape, ref storage);

            Assert.Single(statics);
        }
        finally
        {
            simulation.Dispose();
            dispatcher.Dispose();
            pool.Clear();
        }
    }
}

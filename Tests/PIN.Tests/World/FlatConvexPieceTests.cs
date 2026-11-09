using System;
using System.Linq;
using System.Numerics;
using Shared.Collision.Tagfile;
using Xunit;

namespace PIN.Tests.World;

/// <summary>Round 31 (ACT-104): flat Havok convex pieces get a thin slab along their own plane, not a diagonal box.</summary>
public sealed class FlatConvexPieceTests
{
    [Fact]
    public void TiltedFlatQuad_IsExtrudedAlongItsNormal()
    {
        // a 4 x 4 m panel tilted 45 degrees about X
        var s = MathF.Sqrt(0.5f);
        Vector3[] quad = [new(0, 0, 0), new(4, 0, 0), new(4, 4 * s, 4 * s), new(0, 4 * s, 4 * s)];

        var slab = TagfileLoader.ExtrudeFlat(quad);

        Assert.NotNull(slab);
        Assert.Equal(8, slab!.Length);
        var normal = Vector3.Normalize(new Vector3(0, -s, s));
        foreach (var v in slab.Skip(4))
        {
            var depth = MathF.Abs(Vector3.Dot(v, normal));
            Assert.InRange(depth, TagfileLoader.FlatPieceThickness - 1e-4f, TagfileLoader.FlatPieceThickness + 1e-4f);
        }
    }

    [Fact]
    public void RealVolume_IsNotTreatedAsFlat()
    {
        Vector3[] cube = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new(1, 1, 1)];
        Assert.Null(TagfileLoader.ExtrudeFlat(cube));
    }

    [Fact]
    public void CollinearPoints_HaveNoPlane()
    {
        Vector3[] line = [new(0, 0, 0), new(1, 0, 0), new(2, 0, 0), new(3, 0, 0)];
        Assert.Null(TagfileLoader.ExtrudeFlat(line));
    }
}

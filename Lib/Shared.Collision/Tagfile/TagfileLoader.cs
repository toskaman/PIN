using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuUtilities;
using BepuUtilities.Memory;
using Serilog;
using Shared.Collision.Tagfile.Binary;
using Shared.Collision.Tagfile.Models;
using static Shared.Collision.Tagfile.BepuData;

namespace Shared.Collision.Tagfile;

public class TagfileLoader
{
    private static readonly ILogger _logger = Log.ForContext<TagfileLoader>();

    public TagfileLoader(Simulation simulation, BufferPool pool, ThreadDispatcher dispatcher)
    {
        Simulation = simulation;
        BufferPool = pool;
        ThreadDispatcher = dispatcher;

        PlaceholderBox = Simulation.Shapes.Add(new Box(0.5f * 2, 0.5f * 2, 0.5f * 2));
    }

    public Simulation Simulation { get; protected set; }
    public BufferPool BufferPool { get; private set; }
    public ThreadDispatcher ThreadDispatcher { get; private set; }
    public TypedIndex PlaceholderBox { get; private set; }

    public StaticDescription[] ProcessTagfileBytes(byte[] hkxBytes)
    {
        return ProcessTagfileBytes(hkxBytes, [], []);
    }

    public StaticDescription[] ProcessTagfileBytes(byte[] hkxBytes, VertBlockContent[] vertBlocks, IndiceBlockContent[] indiceBlocks)
    {
        try
        {
            var parser = new TagfileDictionaryParser();
            var tagfileResult = parser.ParseAsync(hkxBytes).Result;

            var tagfileObjects = TagfileObjectConverter.Convert(tagfileResult, out _);

            var asset = new TagfileAsset
            {
                VertBlocks = vertBlocks,
                IndiceBlocks = indiceBlocks,
                TagfileObjects = tagfileObjects,
            };

            var myLayer = asset as ITagfileExternalStorage;
            var root = asset.GetTagfileObject("X0001") ?? asset.GetTagfileObject("#0001");

            if (root == null)
            {
                _logger.Error("ProcessTagfileBytes has no root object");
                return [];
            }

            return ProcessObject(root, ref myLayer);
        }
        catch (Exception e)
        {
            _logger.Error("ProcessTagfileBytes Failed {exceptionMessage} ({exceptionType})\n{more}", e.Message, e.GetType().Name, e.StackTrace);
            return [];
        }
    }

    public StaticDescription[] ProcessObject(BaseTagfileObject obj, ref ITagfileExternalStorage layer)
    {
        return ProcessTagObject(obj, ref layer);
    }

    private StaticDescription[] ProcessTagObject(BaseTagfileObject? obj, ref ITagfileExternalStorage layer)
    {
        if (obj == null)
        {
            return [];
        }

        switch (obj)
        {
            // Shapes
            case HkpBoxShapeObject box:
                return ProcessShape(box, ref layer);
            case HkpSphereShapeObject sphere:
                return ProcessShape(sphere, ref layer);
            case HkpCapsuleShapeObject capsule:
                return ProcessShape(capsule, ref layer);
            case HkpCylinderShapeObject cylinder:
                return ProcessShape(cylinder, ref layer);
            case HkpStorageExtendedMeshShape storageExtendedMesh:
                return ProcessShape(storageExtendedMesh, ref layer);
            case HkpExtendedMeshShapeObject extendedMesh:
                return ProcessShape(extendedMesh, ref layer);
            case HkpConvexVerticesShapeObject convexVertices:
                return ProcessShape(convexVertices, ref layer);

            // Containers
            case HkpListShapeObject list:
                return ProcessContainer(list, ref layer);
            case HkpMoppBvTreeShapeObject moppBvTree:
                return ProcessContainer(moppBvTree, ref layer);
            case HkRootLevelContainerObject rootContainer:
                return ProcessContainer(rootContainer, ref layer);
            case HkpRigidBody rigidBody:
                return ProcessContainer(rigidBody, ref layer);

            // Modifiers
            case HkpConvexTranslateShapeObject convexTranslate:
                return ProcessModifier(convexTranslate, ref layer);
            case HkpTransformShapeObject transform:
                return ProcessModifier(transform, ref layer);
            case HkpConvexTransformShapeObject convexTransform:
                return ProcessModifier(convexTransform, ref layer);

            default:
                break;
        }

        _logger.Warning("ProcessTagObject could not process an object {obj}", obj);
        return [];
    }

    private StaticDescription[] ProcessContainer(HkpListShapeObject obj, ref ITagfileExternalStorage layer)
    {
        List<StaticDescription> result = [];

        foreach (var childInfo in obj.ChildInfo)
        {
            var childObj = layer.GetTagfileObject(childInfo.Shape);
            try
            {
                var childStaticArr = ProcessTagObject(childObj, ref layer);
                result.AddRange(childStaticArr);
            }
            catch (NotImplementedException)
            {
                _logger.Warning("Ignoring child {childObject} of {parentObject} because support is not implemented", childObj, obj);
            }
        }

        return [.. result];
    }

    private StaticDescription[] ProcessContainer(HkpMoppBvTreeShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var childObj = layer.GetTagfileObject(obj.Child);
        return ProcessTagObject(childObj, ref layer);
    }

    private StaticDescription[] ProcessContainer(HkRootLevelContainerObject obj, ref ITagfileExternalStorage layer)
    {
        List<StaticDescription> result = [];

        foreach (var namedVariant in obj.NamedVariants)
        {
            var childObj = layer.GetTagfileObject(namedVariant.Variant);

            if (childObj == null || childObj.Class != "hkpRigidBody")
            {
                _logger.Warning("Ignoring named variant {name} {class}", childObj?.Name, childObj?.Class);
                continue;
            }

            try
            {
                var childStaticArr = ProcessTagObject(childObj, ref layer);
                result.AddRange(childStaticArr);
            }
            catch (NotImplementedException)
            {
                _logger.Warning("Ignoring child {childObject} of {parentObject} because support is not implemented", childObj, obj);
            }
        }

        return [.. result];
    }

    private StaticDescription[] ProcessContainer(HkpRigidBody obj, ref ITagfileExternalStorage layer)
    {
        var childShapeObj = layer.GetTagfileObject(obj.Collidable.Shape);
        var childShapeStaticArr = ProcessTagObject(childShapeObj, ref layer);
        var transformObj = obj.Motion.Transform;

        var pos = new Vector3(transformObj[3][0], transformObj[3][1], transformObj[3][2]);

        _logger.Debug("HkpRigidBody pos to {x}, {y}, {z}", pos.X, pos.Y, pos.Z);
        var matrix = new Matrix4x4(
            transformObj[0][0],
            transformObj[0][1],
            transformObj[0][2],
            0,
            transformObj[1][0],
            transformObj[1][1],
            transformObj[1][2],
            0,
            transformObj[2][0],
            transformObj[2][1],
            transformObj[2][2],
            0,
            0,
            0,
            0,
            0);
        var rot = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));
        var parentPose = new RigidPose(pos, rot);

        return [.. childShapeStaticArr.Select(childShapeStatic =>
        {
            // Apply the transform of hkpRigidBody directly to the children without losing their local poses
            RigidPose.MultiplyWithoutOverlap(childShapeStatic.Pose, parentPose, out var transformedPose);
            childShapeStatic.Pose = transformedPose;
            return childShapeStatic;
        })];
    }

    private StaticDescription[] ProcessModifier(HkpConvexTranslateShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var childShapeObj = layer.GetTagfileObject(obj.ChildShape);
        var childShapeStaticArr = ProcessTagObject(childShapeObj, ref layer);

        var pos = new Vector3(obj.Translation[0], obj.Translation[1], obj.Translation[2]);

        return [.. childShapeStaticArr.Select(childShapeStatic =>
        {
            childShapeStatic.Pose.Position = pos;
            return childShapeStatic;
        })];
    }

    private StaticDescription[] ProcessModifier(HkpTransformShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var childShapeObj = layer.GetTagfileObject(obj.ChildShape);
        var childShapeStaticArr = ProcessTagObject(childShapeObj, ref layer);

        var rot = new Quaternion(obj.Rotation[0], obj.Rotation[1], obj.Rotation[2], obj.Rotation[3]);
        var pos = new Vector3(obj.Transform[3][0], obj.Transform[3][1], obj.Transform[3][2]);

        return [.. childShapeStaticArr.Select(childShapeStatic =>
        {
            if (childShapeStatic.Shape.Type == Mesh.Id)
            {
                /*
                Spent a day testing before landing on this fix, hopefully it lasts...
                The issue occurs when hkpExtendedMeshShape triangle subpart has translation, and then somewhere in the lineage there is a parent hkpTransformShape to position the whole shape in the world.
                Calling Recenter was the only thing that seemed to help, I suspect there may be some relation to these meshes having scaling as well.
                However, we still have other hkpExtendedMeshShapes with triangle subparts and translation that are not supposed to be repositioned, so I landed on calling it before we reposition it with the transform.
                */
                ref var mesh = ref Simulation.Shapes.GetShape<Mesh>(childShapeStatic.Shape.Index);
                mesh.Recenter(-childShapeStatic.Pose.Position);
            }

            childShapeStatic.Pose.Orientation = rot;
            childShapeStatic.Pose.Position = pos;
            return childShapeStatic;
        })];
    }

    private StaticDescription[] ProcessModifier(HkpConvexTransformShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var childShapeObj = layer.GetTagfileObject(obj.ChildShape);
        var childShapeStaticArr = ProcessTagObject(childShapeObj, ref layer);

        var pos = new Vector3(obj.Transform[3][0], obj.Transform[3][1], obj.Transform[3][2]);
        var matrix = new Matrix4x4(
            obj.Transform[0][0],
            obj.Transform[0][1],
            obj.Transform[0][2],
            0,
            obj.Transform[1][0],
            obj.Transform[1][1],
            obj.Transform[1][2],
            0,
            obj.Transform[2][0],
            obj.Transform[2][1],
            obj.Transform[2][2],
            0,
            0,
            0,
            0,
            0);
        var rot = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));

        return [.. childShapeStaticArr.Select(childShapeStatic =>
        {
            childShapeStatic.Pose.Orientation = rot;
            childShapeStatic.Pose.Position = pos;
            return childShapeStatic;
        })];
    }

    private StaticDescription[] ProcessShape(HkpBoxShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var box = new Box(obj.HalfExtents[0] * 2, obj.HalfExtents[1] * 2, obj.HalfExtents[2] * 2);
        var stat = new StaticDescription(RigidPose.Identity, Simulation.Shapes.Add(box));
        return [stat];
    }

    private StaticDescription[] ProcessShape(HkpSphereShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var sphere = new Sphere(obj.Radius);
        var stat = new StaticDescription(RigidPose.Identity, Simulation.Shapes.Add(sphere));
        return [stat];
    }

    private StaticDescription[] ProcessShape(HkpCapsuleShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var rad = obj.Radius;
        var top = new Vector3(obj.VertexA[0], obj.VertexA[1], obj.VertexA[2]);
        var bot = new Vector3(obj.VertexB[0], obj.VertexB[1], obj.VertexB[2]);
        var mid = Vector3.Multiply(Vector3.Add(top, bot), 0.5f);
        var len = Vector3.Distance(top, bot);
        var dir = Vector3.Normalize(Vector3.Subtract(bot, top));
        var up = new Vector3(0, 1, 0); // Since the Capsule is Y-aligned in BepuPhysics
        QuaternionEx.GetQuaternionBetweenNormalizedVectors(up, dir, out Quaternion rot); // Rotate from Y-aligned to the Z-aligned based direction
        var capsule = new Capsule(rad, len);

        var pose = new RigidPose(mid, rot);
        var stat = new StaticDescription(pose, Simulation.Shapes.Add(capsule));
        return [stat];
    }

    private StaticDescription[] ProcessShape(HkpCylinderShapeObject obj, ref ITagfileExternalStorage layer)
    {
        var top = new Vector3(obj.VertexA[0], obj.VertexA[1], obj.VertexA[2]);
        var bot = new Vector3(obj.VertexB[0], obj.VertexB[1], obj.VertexB[2]);
        var mid = Vector3.Multiply(Vector3.Add(top, bot), 0.5f);
        var len = Vector3.Distance(top, bot);
        var dir = Vector3.Normalize(Vector3.Subtract(bot, top));
        var up = new Vector3(0, 1, 0); // Since the Cylinder is Y-aligned in BepuPhysics
        QuaternionEx.GetQuaternionBetweenNormalizedVectors(up, dir, out Quaternion rot); // Rotate from Y-aligned to the Z-aligned based direction
        var rad = obj.CylRadius;
        var cylinder = new Cylinder(rad, len);

        var pose = new RigidPose(mid, rot);
        var stat = new StaticDescription(pose, Simulation.Shapes.Add(cylinder));
        return [stat];
    }

    private StaticDescription[] ProcessShape(HkpStorageExtendedMeshShape obj, ref ITagfileExternalStorage layer)
    {
        List<StaticDescription> result = [];

        for (int i = 0; i < obj.TrianglesSubparts.Length; i++)
        {
            var tripart = obj.TrianglesSubparts[i];

            if (i >= obj.Meshstorage.Length || string.IsNullOrEmpty(obj.Meshstorage[i]))
            {
                _logger.Warning("HkpStorageExtendedMeshShape {name} has no meshstorage for subpart {i}", obj.Name, i);
                continue;
            }

            var storageObj = layer.GetTagfileObject(obj.Meshstorage[i]);
            if (storageObj is not HkpStorageExtendedMeshShapeMeshSubpartStorage storage)
            {
                _logger.Warning("HkpStorageExtendedMeshShape {name} meshstorage[{i}] is not HkpStorageExtendedMeshShapeMeshSubpartStorage ({actual})", obj.Name, i, storageObj?.Class);
                continue;
            }

            var vertices = new Vector3[storage.Vertices.Length];
            for (int v = 0; v < storage.Vertices.Length; v++)
            {
                var vec4 = storage.Vertices[v];
                vertices[v] = new Vector3(vec4.X, vec4.Y, vec4.Z);
            }

            uint[] indices;
            if (storage.Indices16.Length > 0)
            {
                indices = storage.Indices16;
            }
            else if (storage.Indices32.Length > 0)
            {
                indices = storage.Indices32;
            }
            else if (storage.Indices8.Length > 0)
            {
                indices = storage.Indices8;
            }
            else
            {
                _logger.Warning("HkpStorageExtendedMeshShape {name} meshstorage[{i}] has no indices", obj.Name, i);
                continue;
            }

            var stride = tripart.IndexStriding > 0 ? tripart.IndexStriding : 4;
            var numTriangles = indices.Length / stride;
            if (numTriangles == 0)
            {
                // An empty sub-part (fewer indices than one triangle) made Bepu throw and lost the whole tagfile (zone 864).
                _logger.Debug("HkpStorageExtendedMeshShape {name} meshstorage[{i}] has no complete triangle, skipped", obj.Name, i);
                continue;
            }

            var triangles = new TriangleContent[numTriangles];

            for (uint t = 0; t < numTriangles; t++)
            {
                var offset = t * stride;
                ref var triangle = ref triangles[t];
                triangle.A = vertices[indices[offset + 2]];
                triangle.B = vertices[indices[offset + 1]];
                triangle.C = vertices[indices[offset]];
            }

            var meshContent = new MeshContent(triangles);

            var transform = tripart.Transform;
            var rot = Quaternion.Normalize(new Quaternion(transform[1][0], transform[1][1], transform[1][2], transform[1][3]));
            var scale = new Vector3(transform[2][0], transform[2][1], transform[2][2]);
            var pos = new Vector3(transform[0][0], transform[0][1], transform[0][2]);

            var mesh = LoadMeshContent(meshContent, BufferPool, scale, ThreadDispatcher);

            var pose = new RigidPose(pos, rot);
            result.Add(new StaticDescription(pose, Simulation.Shapes.Add(mesh)));
        }

        foreach (var shapepart in obj.ShapesSubparts)
        {
            foreach (var childShape in shapepart.ChildShapes)
            {
                var childShapeObj = layer.GetTagfileObject(childShape);
                try
                {
                    var childShapeStaticArr = ProcessTagObject(childShapeObj, ref layer);
                    result.AddRange(childShapeStaticArr);
                }
                catch (NotImplementedException)
                {
                    _logger.Warning("Ignoring child {childShapeObj} of {shapepart} because support is not implemented", childShapeObj, shapepart);
                }
            }
        }

        return [.. result];
    }

    private StaticDescription[] ProcessShape(HkpExtendedMeshShapeObject obj, ref ITagfileExternalStorage layer)
    {
        List<StaticDescription> result = [];

        foreach (var tripart in obj.TrianglesSubparts)
        {
            ushort blockIndicator = (ushort)(tripart.UserData & 0xFFFF);
            ref var vertices = ref layer.VertBlocks[blockIndicator].Verts;
            ref var indices = ref layer.IndiceBlocks[blockIndicator].Indices;
            if (indices.Length == 0)
            {
                _logger.Debug("HkpExtendedMeshShape {name} sub-part {block} has no triangle, skipped", obj.Name, blockIndicator);
                continue;
            }

            var triangles = new TriangleContent[indices.Length];
            for (uint indiceIdx = 0; indiceIdx < indices.Length; indiceIdx++)
            {
                ref var indice = ref indices[indiceIdx];
                ref var triangle = ref triangles[indiceIdx];
                triangle.A = vertices[indice[2]];
                triangle.B = vertices[indice[1]];
                triangle.C = vertices[indice[0]];
            }

            var meshContent = new MeshContent(triangles);

            var transform = tripart.Transform;
            var rot = Quaternion.Normalize(new Quaternion(transform[1][0], transform[1][1], transform[1][2], transform[1][3]));
            var scale = new Vector3(transform[2][0], transform[2][1], transform[2][2]);
            var pos = new Vector3(transform[0][0], transform[0][1], transform[0][2]);

            var mesh = LoadMeshContent(meshContent, BufferPool, scale, ThreadDispatcher);

            var pose = new RigidPose(pos, rot);
            result.Add(new StaticDescription(pose, Simulation.Shapes.Add(mesh)));
        }

        foreach (var shapepart in obj.ShapesSubparts)
        {
            foreach (var childShape in shapepart.ChildShapes)
            {
                var childShapeObj = layer.GetTagfileObject(childShape);
                try
                {
                    var childShapeStaticArr = ProcessTagObject(childShapeObj, ref layer);
                    result.AddRange(childShapeStaticArr);
                }
                catch (NotImplementedException)
                {
                    _logger.Warning("Ignoring child {childShapeObj} of {shapepart} because support is not implemented", childShapeObj, shapepart);
                }
            }
        }

        return [.. result];
    }

    private StaticDescription[] ProcessShape(HkpConvexVerticesShapeObject obj, ref ITagfileExternalStorage layer)
    {
        try
        {
            /*
            Some of the data is not compatible with bepu (or not correctly parsed/prepared by us).
            CreateShape has an assert "Convex hull procedure should not output degenerate faces.", but since its an assert we can't easily deal with it.
            We work with the helper directly so that we can use our own validation function.
            */
            Vector3[] vertices = UnrotateRotatedVertices(obj.RotatedVertices, obj.NumVertices);

            // Round 31 (ACT-104): the vertices are in world space, often thousands of metres from the origin; the hull
            // is built around their own centre (float precision), then put back in place.
            var origin = Vector3.Zero;
            foreach (var v in vertices)
            {
                origin += v;
            }

            origin = vertices.Length > 0 ? origin / vertices.Length : Vector3.Zero;
            var worldVertices = vertices;
            vertices = new Vector3[worldVertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = worldVertices[i] - origin;
            }

            // Round 26: near-duplicate vertices are a usual cause of degenerate hulls; retry without them.
            // Round 31: flat pieces (floors, panels, 4-316 coplanar vertices) are not volumes, which the hull builder
            // cannot handle; a box bounding a tilted flat piece filled the space across its diagonal. Such a piece is
            // given a 5 cm thickness along its own normal, which keeps its exact outline and orientation.
            var distinct = DistinctVertices(vertices);
            if (TryHull(vertices, origin, out var built) ||
                (distinct.Length >= 4 && distinct.Length < vertices.Length && TryHull(distinct, origin, out built)) ||
                (ExtrudeFlat(distinct) is { } slab && TryHull(slab, origin, out built)))
            {
                return [built];
            }

            _logger.Warning("Failed to process hkpConvexVerticesShape {pointer} ({count} vertices, not flat): using the bounding box of its vertices.", obj.Name, obj.NumVertices);
            return [BoundsBox(worldVertices)];
        }
        catch (Exception ex)
        {
            _logger.Warning("Failed to process hkpConvexVerticesShape {pointer}. Exception: {exceptionMessage} ({exceptionType}) \n{more}", obj.Name, ex.Message, ex.GetType().Name, ex.StackTrace);
            return [new StaticDescription(RigidPose.Identity, PlaceholderBox)];
        }
    }

    /// <summary>Builds the Bepu hull of <paramref name="local"/> (vertices relative to <paramref name="origin"/>).</summary>
    private bool TryHull(Vector3[] local, Vector3 origin, out StaticDescription description)
    {
        description = default;
        if (local.Length < 4)
        {
            return false;
        }

        ConvexHullHelper.ComputeHull(local, BufferPool, out HullData hullData);
        if (!IsHullFaceValid(local, hullData))
        {
            hullData.Dispose(BufferPool);
            return false;
        }

        ConvexHullHelper.CreateShape(local, hullData, BufferPool, out Vector3 center, out ConvexHull convexHull);
        if (convexHull.Points.Length == 0)
        {
            return false;
        }

        description = new StaticDescription(new RigidPose(center + origin), Simulation.Shapes.Add(convexHull));
        return true;
    }

    /// <summary>Thickness given to flat convex pieces.</summary>
    public const float FlatPieceThickness = 0.05f;

    /// <summary>
    /// The vertices plus a copy pushed <see cref="FlatPieceThickness"/> below their plane, or null when they are not
    /// flat (or are a line/point, which has no plane).
    /// </summary>
    public static Vector3[]? ExtrudeFlat(Vector3[] vertices)
    {
        if (vertices.Length < 3)
        {
            return null;
        }

        var p0 = vertices[0];
        var p1 = p0;
        foreach (var v in vertices)
        {
            if (Vector3.DistanceSquared(v, p0) > Vector3.DistanceSquared(p1, p0))
            {
                p1 = v;
            }
        }

        var axis = p1 - p0;
        if (axis.LengthSquared() < 1e-8f)
        {
            return null;
        }

        var normal = Vector3.Zero;
        foreach (var v in vertices)
        {
            var n = Vector3.Cross(axis, v - p0);
            if (n.LengthSquared() > normal.LengthSquared())
            {
                normal = n;
            }
        }

        if (normal.LengthSquared() < 1e-10f)
        {
            return null;
        }

        normal = Vector3.Normalize(normal);
        float extent = 0f;
        foreach (var v in vertices)
        {
            extent = MathF.Max(extent, MathF.Abs(Vector3.Dot(v - p0, normal)));
        }

        if (extent > FlatPieceThickness * 0.5f)
        {
            return null; // a real volume: the hull failure has another cause
        }

        var result = new Vector3[vertices.Length * 2];
        for (int i = 0; i < vertices.Length; i++)
        {
            result[i] = vertices[i];
            result[vertices.Length + i] = vertices[i] - (normal * FlatPieceThickness);
        }

        return result;
    }

    /// <summary>
    /// Round 26: fallback for a convex piece Bepu cannot hull - the box bounding its vertices, where the piece is. The
    /// old fallback was a 1 m placeholder box at the piece origin: a stray block plus a hole where the piece should be.
    /// </summary>
    private StaticDescription BoundsBox(Vector3[] vertices)
    {
        if (vertices.Length == 0)
        {
            return new StaticDescription(RigidPose.Identity, PlaceholderBox);
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in vertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        var size = Vector3.Max(max - min, new Vector3(0.05f));
        return new StaticDescription(new RigidPose((min + max) * 0.5f), Simulation.Shapes.Add(new Box(size.X, size.Y, size.Z)));
    }

    private static Vector3[] DistinctVertices(Vector3[] vertices)
    {
        const float cell = 1e-3f;
        var seen = new HashSet<(int, int, int)>();
        var result = new List<Vector3>(vertices.Length);
        foreach (var v in vertices)
        {
            if (seen.Add(((int)MathF.Round(v.X / cell), (int)MathF.Round(v.Y / cell), (int)MathF.Round(v.Z / cell))))
            {
                result.Add(v);
            }
        }

        return [.. result];
    }

    private Vector3[] UnrotateRotatedVertices(Vector4[][] rotatedVertices, uint numVertices)
    {
        Vector3[] vertices = new Vector3[numVertices];
        var vert = 0;
        for (int i = 0; i < rotatedVertices.Length; i++)
        {
            vertices[vert++] = new Vector3(rotatedVertices[i][0].X, rotatedVertices[i][1].X, rotatedVertices[i][2].X);
            if (vert == numVertices)
            {
                break;
            }

            vertices[vert++] = new Vector3(rotatedVertices[i][0].Y, rotatedVertices[i][1].Y, rotatedVertices[i][2].Y);
            if (vert == numVertices)
            {
                break;
            }

            vertices[vert++] = new Vector3(rotatedVertices[i][0].Z, rotatedVertices[i][1].Z, rotatedVertices[i][2].Z);
            if (vert == numVertices)
            {
                break;
            }

            vertices[vert++] = new Vector3(rotatedVertices[i][0].W, rotatedVertices[i][1].W, rotatedVertices[i][2].W);
            if (vert == numVertices)
            {
                break;
            }
        }

        return vertices;
    }

    private bool IsHullFaceValid(Span<Vector3> points, HullData hullData)
    {
        float volume = 0f;
        Vector3 centerNumerator = default;

        for (int faceIndex = 0; faceIndex < hullData.FaceStartIndices.Length; ++faceIndex)
        {
            hullData.GetFace(faceIndex, out var face);
            for (int ti = 2; ti < face.VertexCount; ++ti)
            {
                var a = points[face[0]];
                var b = points[face[ti - 1]];
                var c = points[face[ti]];
                float volTri = (1f / 6f) * Vector3.Dot(Vector3.Cross(b, a), c);
                volume += volTri;
                centerNumerator += (a + b + c) * volTri;
            }
        }

        Vector3 center = centerNumerator / (volume * 4f);

        if (float.IsNaN(center.X) || float.IsNaN(center.Y) || float.IsNaN(center.Z) ||
            float.IsInfinity(center.X) || float.IsInfinity(center.Y) || float.IsInfinity(center.Z))
        {
            return false;
        }

        const float MinSummedNormalLen = 5e-10f;
        const float MinSummedNormalSq = MinSummedNormalLen * MinSummedNormalLen;

        for (int faceIndex = 0; faceIndex < hullData.FaceStartIndices.Length; ++faceIndex)
        {
            hullData.GetFace(faceIndex, out var face);

            Vector3 faceNormal = default;
            var facePivot = points[face[0]] - center;
            var previousOffset = (points[face[1]] - center) - facePivot;

            for (int i = 2; i < face.VertexCount; ++i)
            {
                var offset = (points[face[i]] - center) - facePivot;
                faceNormal += Vector3.Cross(previousOffset, offset);
                previousOffset = offset;
            }

            if (faceNormal.LengthSquared() < MinSummedNormalSq)
            {
                return false;
            }
        }

        return true;
    }
}

using System.Collections.Generic;
using System.IO;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using GameServer.Physics;
using GameServer.Systems.SystemEvents;
using Xunit;

namespace PIN.Tests.Physics;

/// <summary>
///    Covers <see cref="PhysicsEngine.RewindRaycast"/> (hitscan lag compensation /
///    "hitbox rewind"): a raycast performed as though a target entity's hitbox were at a
///    past position, with the body restored to its true current pose once the raycast
///    completes - the mechanism ProjectileSim uses so a shooter's ping doesn't force them
///    to lead a target that has already moved server-side.
///
///    These tests build a real <see cref="PhysicsEngine"/> (same construction pattern as
///    <see cref="PoseLoaderTests.TestGroundHeightAtCopacabanaSpawn"/>) rather than a fake,
///    since the whole point is to exercise the actual BepuPhysics body pose mutate/raycast/
///    restore sequence. A raw sphere body is registered directly via the engine's internal
///    entity-id/body-handle maps (exposed <c>internal</c> for this purpose, via
///    <c>InternalsVisibleTo("PIN.Tests")</c>) instead of going through
///    <c>CreateKineticEntity</c>, so no real game asset/hitbox data is required.
/// </summary>
public class RewindRaycastTests
{
    private const string MapsPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\maps";
    private const string AssetDbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\assetdb";

    private static PhysicsEngine? CreateEngineOrNull()
    {
        if (!Directory.Exists(MapsPath))
        {
            // Matches the skip convention already used by PoseLoaderTests: these
            // integration tests require the real Firefall client assets, which are
            // not guaranteed to be present in every environment this suite runs in.
            return null;
        }

        return new PhysicsEngine(new PhysicsEngineSettings
        {
            ZoneId = 448,
            MapsPath = MapsPath,
            AssetDBPath = AssetDbPath,
            LoadMapsCollision = false,
            ForceReload = false,
        }, new EventBus(), null);
    }

    private static BodyHandle AddSphereEntity(PhysicsEngine pe, ulong entityId, Vector3 position, float radius = 1f)
    {
        var shapeIndex = pe.Simulation.Shapes.Add(new Sphere(radius));
        var pose = new RigidPose(position);
        var collidable = new CollidableDescription(shapeIndex);
        var bodyHandle = pe.Simulation.Bodies.Add(BodyDescription.CreateKinematic(pose, collidable, -1));

        pe._entityIdToBody[entityId] = bodyHandle;
        pe._bodyToEntityId[bodyHandle] = entityId;

        return bodyHandle;
    }

    [Fact]
    public void RewindRaycast_TargetMovedAway_StillHitsAtPastPosition()
    {
        using var pe = CreateEngineOrNull();
        if (pe is null)
        {
            return;
        }

        const ulong targetEntityId = 4242;
        var pastPosition = new Vector3(0, 0, 0);
        var currentPosition = new Vector3(0, 0, 5000); // far off the ray, "moved away" since the shot was fired
        AddSphereEntity(pe, targetEntityId, currentPosition);

        var from = new Vector3(-10, 0, 0);
        var to = new Vector3(10, 0, 0);

        // A plain raycast against the target's real (current) position misses entirely.
        var plainHit = pe.SegmentRayCast(from, to, ignoreEntityId: 0);
        Assert.False(plainHit.Hit);

        // The same raycast, rewound to where the target actually was when the shot was
        // fired, hits it.
        var rewound = pe.RewindRaycast(from, to, ignoreEntityId: 0, new Dictionary<ulong, Vector3>
        {
            [targetEntityId] = pastPosition,
        });

        Assert.True(rewound.Hit);
        Assert.Equal(targetEntityId, rewound.HitEntityId);
    }

    [Fact]
    public void RewindRaycast_RestoresBodyToItsTruePoseAfterReturning()
    {
        using var pe = CreateEngineOrNull();
        if (pe is null)
        {
            return;
        }

        const ulong targetEntityId = 4243;
        var currentPosition = new Vector3(0, 0, 5000);
        var bodyHandle = AddSphereEntity(pe, targetEntityId, currentPosition);

        pe.RewindRaycast(new Vector3(-10, 0, 0), new Vector3(10, 0, 0), ignoreEntityId: 0, new Dictionary<ulong, Vector3>
        {
            [targetEntityId] = new Vector3(0, 0, 0),
        });

        var poseAfter = pe.Simulation.Bodies[bodyHandle].Pose;
        Assert.Equal(currentPosition, poseAfter.Position);
    }

    [Fact]
    public void RewindRaycast_UnknownEntityId_IsIgnoredRatherThanThrowing()
    {
        using var pe = CreateEngineOrNull();
        if (pe is null)
        {
            return;
        }

        var result = pe.RewindRaycast(new Vector3(-10, 0, 0), new Vector3(10, 0, 0), ignoreEntityId: 0, new Dictionary<ulong, Vector3>
        {
            [999999] = new Vector3(0, 0, 0),
        });

        Assert.False(result.Hit);
    }

    [Fact]
    public void RewindRaycast_EmptyRewindMap_BehavesLikePlainSegmentRayCast()
    {
        using var pe = CreateEngineOrNull();
        if (pe is null)
        {
            return;
        }

        const ulong targetEntityId = 4244;
        var position = new Vector3(0, 0, 0);
        AddSphereEntity(pe, targetEntityId, position);

        var from = new Vector3(-10, 0, 0);
        var to = new Vector3(10, 0, 0);

        var plain = pe.SegmentRayCast(from, to, ignoreEntityId: 0);
        var rewound = pe.RewindRaycast(from, to, ignoreEntityId: 0, new Dictionary<ulong, Vector3>());

        Assert.Equal(plain.Hit, rewound.Hit);
        Assert.Equal(plain.HitEntityId, rewound.HitEntityId);
    }
}

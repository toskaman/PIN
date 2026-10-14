using System;
using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB.Records.customdata.Encounters;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.World;

/// <summary>
/// Regression cover for BUG-0072 ("Unable to load the required zone" / broken Diamond Head arrival)
/// and BUG-0073 (invisible wall at an already-opened shutter door).
/// </summary>
public class ZoneActivationAndDoorPushTests
{
    private const uint DiamondHeadZoneId = 162;
    private const uint SertaoZoneId = 1030;
    private const uint NewEdenZoneId = 448;

    // BUG-0072: both outbound transitions used to carry TargetOutpostId 0, which left
    // NetworkPlayer.EnterZone with nothing to resolve for the target zone and fell through to a
    // hardcoded New Eden coordinate - placing the arriving player hundreds of metres above
    // Diamond Head's terrain.
    [Fact]
    public void OutboundZoneTransitions_DeclareAnArrivalOutpost()
    {
        var shard = new FakeShard();

        var toDiamondHead = shard.ZoneTransitions.GetTransitions(NewEdenZoneId)
            .Single(t => t.TargetZoneId == DiamondHeadZoneId);
        Assert.NotEqual(0u, toDiamondHead.TargetOutpostId);

        var toSertao = shard.ZoneTransitions.GetTransitions(NewEdenZoneId)
            .Single(t => t.TargetZoneId == SertaoZoneId);
        Assert.NotEqual(0u, toSertao.TargetOutpostId);
    }

    // BUG-0072: the arrival outpost must actually exist in the target zone's data, otherwise
    // EnterZone silently falls back again. Also guards against an arrival point that is really a
    // New Eden coordinate: Diamond Head's playable terrain sits far below New Eden's (~430-640m).
    [Fact]
    public void DiamondHeadArrivalOutpost_ExistsAndSitsInDiamondHead()
    {
        // Deliberately does NOT load the static DB: SDBInterface is global state shared by the whole
        // test run, and several existing test classes assert against hardcoded values that only hold
        // while it is unloaded. This verifies the data when something else has already loaded it.
        var outposts = GameServer.StaticDB.CustomDBInterface.GetZoneOutposts(DiamondHeadZoneId);
        if (outposts == null || outposts.Count == 0)
        {
            return; // Static data is not available on this machine.
        }

        var shard = new FakeShard();
        var arrivalOutpostId = shard.ZoneTransitions.GetTransitions(NewEdenZoneId)
            .Single(t => t.TargetZoneId == DiamondHeadZoneId).TargetOutpostId;

        Assert.True(outposts.ContainsKey(arrivalOutpostId), $"Outpost {arrivalOutpostId} must exist in zone {DiamondHeadZoneId}");

        var arrival = outposts[arrivalOutpostId];
        Assert.Equal(DiamondHeadZoneId, arrival.ZoneId);
        Assert.True(arrival.Position.Z < 300f, $"Diamond Head arrival should be at Diamond Head altitude, got Z={arrival.Position.Z}");
    }

    // BUG-0072: the linchpin of the fix. ActivateZone refreshes the client-facing zone timestamp
    // through a header-only read of the target zone file; if that read cannot produce a timestamp
    // for zone 162, the whole fix silently no-ops and the client keeps rejecting the transition.
    [Fact]
    public void ZoneTimestamp_CanBeReadForBothNewEdenAndDiamondHead_WithoutLoadingCollision()
    {
        var mapsPath = FindMapsPath();
        if (mapsPath == null)
        {
            return; // No Firefall installation on this machine.
        }

        var loader = new Shared.Collision.ZoneLoading.ZoneLoader(null, null, null, mapsPath, System.IO.Path.GetTempPath());

        var newEden = loader.ReadZoneTimestamp(NewEdenZoneId);
        var diamondHead = loader.ReadZoneTimestamp(DiamondHeadZoneId);

        Assert.True(newEden.HasValue, "Zone 448 must yield a timestamp");
        Assert.True(diamondHead.HasValue, "Zone 162 must yield a timestamp");

        // A stale timestamp carried over from the startup zone is exactly what BUG-0072 was.
        Assert.NotEqual(newEden!.Value, diamondHead!.Value);
        Assert.Equal(diamondHead.Value, loader.LastZoneTimestamp);
    }

    private static string FindMapsPath()
    {
        string[] candidates =
        [
            @"E:\SteamLibrary\steamapps\common\Firefall\system\maps",
            @"D:\SteamLibrary\steamapps\common\Firefall\system\maps",
            @"C:\SteamLibrary\steamapps\common\Firefall\system\maps",
            @"C:\Program Files (x86)\Steam\steamapps\common\Firefall\system\maps",
            @"C:\Program Files\Steam\steamapps\common\Firefall\system\maps"
        ];

        foreach (var candidate in candidates)
        {
            if (System.IO.File.Exists(System.IO.Path.Combine(candidate, "162.zone")))
            {
                return candidate;
            }
        }

        return null;
    }

    // BUG-0073: the control terminal is offset to one side of the door it opens, so the raw
    // character->door vector is not the direction through the opening. The push must snap to the
    // door's own orientation instead.
    [Fact]
    public void ResolveDoorwayAxis_SnapsToTheDoorsOwnAxis_NotTheRawApproach()
    {
        // Tutorial shutter door 45 in zone 448: pure yaw of ~22.85 degrees.
        var doorOrientation = new Quaternion(0f, 0f, 0.19805665f, 0.9801906f);
        var doorPosition = new Vector3(-193.39482f, -274.729f, 462.4693f);
        var terminalPosition = new Vector3(-190.78f, -274.74f, 462.62f);

        var approach = HorizontalDirection(terminalPosition, doorPosition);
        var axis = DeployableEntity.ResolveDoorwayAxis(doorOrientation, approach);

        Assert.Equal(1.0, axis.Length(), 3);
        Assert.Equal(0.0, axis.Z, 5);

        // Never pushes the character back towards where they came from.
        Assert.True(Vector3.Dot(axis, approach) > 0f);

        // The door's own local +X under a 22.85 degree yaw, sign-corrected to point away from the
        // character - measurably different from the raw approach vector.
        Assert.True(System.Math.Abs(axis.X - -0.921548f) < 0.001f, $"Unexpected axis X: {axis.X}");
        Assert.True(System.Math.Abs(axis.Y - -0.388267f) < 0.001f, $"Unexpected axis Y: {axis.Y}");
        Assert.True(Vector3.Distance(axis, approach) > 0.2f, "Axis should differ from the raw approach direction");
    }

    [Fact]
    public void ResolveDoorwayAxis_WithIdentityOrientation_KeepsTheDominantWorldAxis()
    {
        var approach = Vector3.Normalize(new Vector3(0.95f, 0.05f, 0f));

        var axis = DeployableEntity.ResolveDoorwayAxis(Quaternion.Identity, approach);

        Assert.Equal(1.0, axis.X, 3);
        Assert.Equal(0.0, axis.Y, 3);
    }

    // BUG-0073: opening a door now reports the door's full pose, because the push needs the
    // orientation and not just the position.
    [Fact]
    public void OpenNearbyShutterDoors_ReturnsRemovedDoorPose()
    {
        var shard = new FakeShard();
        var doorPosition = new Vector3(-193.39f, -274.73f, 462.47f);
        var doorOrientation = new Quaternion(0f, 0f, 0.19805665f, 0.9801906f);

        var door = new DeployableEntity(shard, 0x45101, 3014, 0);
        door.SetPosition(doorPosition);
        door.Orientation = doorOrientation;
        shard.EntityMan.Add(door.EntityId, door);

        var removed = DeployableEntity.OpenNearbyShutterDoors(shard, new Vector3(-190.78f, -274.74f, 462.62f), 15.0f);

        Assert.False(shard.Entities.ContainsKey(door.EntityId));
        var reported = Assert.Single(removed);
        Assert.Equal(doorPosition, reported.Position);
        Assert.Equal(doorOrientation, reported.Orientation);
    }

    // BUG-0073 end to end: the character ends up on the far side of the doorway.
    [Fact]
    public void PushCharacterThroughDoors_PutsTheCharacterOnTheFarSideOfTheDoor()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);

        var character = new CharacterEntity(shard, 10101, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var doorPosition = new Vector3(-193.39f, -274.73f, 462.47f);
        var doorOrientation = new Quaternion(0f, 0f, 0.19805665f, 0.9801906f);
        var startPosition = new Vector3(-190.78f, -274.74f, 462.62f);
        character.SetPosition(startPosition);

        // Measure both positions against one fixed axis, derived from where the character started.
        var axis = DeployableEntity.ResolveDoorwayAxis(doorOrientation, HorizontalDirection(startPosition, doorPosition));
        var startSide = SignedDistanceAlong(startPosition, doorPosition, axis);

        DeployableEntity.PushCharacterThroughDoors(
            shard,
            character,
            [new DeployableEntity.OpenedDoor(doorPosition, doorOrientation)]);

        var endSide = SignedDistanceAlong(character.Position, doorPosition, axis);

        Assert.True(startSide < 0f, $"Character should start on the near side, got {startSide}");
        Assert.True(endSide > 0f, $"Character should end on the far side, got {endSide}");
        Assert.Equal(3.0, Vector2.Distance(
            new Vector2(character.Position.X, character.Position.Y),
            new Vector2(doorPosition.X, doorPosition.Y)), 2);
    }

    // BUG-0073 guard: the push must never become a long-distance teleport if it is ever wired into
    // a context (such as a mission stage) that fires while the player is nowhere near the door.
    [Fact]
    public void PushCharacterThroughDoors_IgnoresDoorsFarFromTheCharacter()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);

        var character = new CharacterEntity(shard, 10102, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var startPosition = new Vector3(0f, 0f, 100f);
        character.SetPosition(startPosition);

        DeployableEntity.PushCharacterThroughDoors(
            shard,
            character,
            [new DeployableEntity.OpenedDoor(new Vector3(-193.39f, -274.73f, 462.47f), Quaternion.Identity)]);

        Assert.Equal(startPosition, character.Position);
    }

    // BUG-0071: the NPE glider mission is supposed to make you fly through rings. Before the ring
    // course existed, no ring was ever spawned and the objective completed off the pad touch.
    [Fact]
    public void NpeGliderCourse_IsDefinedForTheVeridesPad_AndRunsToTheMountainBase()
    {
        var padPosition = new Vector3(-251.89f, -339.07f, 472.70f);

        var course = GliderRingCourseDef.FindForPad(448, padPosition);

        Assert.NotNull(course);
        Assert.Equal(471u, course.MissionId);
        Assert.NotEmpty(course.Rings);

        // First ring is ahead of the pad, last ring is close to the destination the objective names.
        var firstRingDistanceFromPad = Vector3.Distance(course.Rings[0], course.PadPosition);
        var lastRingDistanceFromEnd = Vector3.Distance(course.Rings[^1], course.Destination);
        Assert.True(firstRingDistanceFromPad > 10f, "First ring should not sit on top of the pad");
        Assert.True(lastRingDistanceFromEnd < Vector3.Distance(course.PadPosition, course.Destination) / 2f,
            "Last ring should be in the second half of the glide, near the destination");

        // The course descends overall, as a glide does.
        Assert.True(course.Rings[^1].Z < course.Rings[0].Z, "Course should descend");
    }

    [Fact]
    public void GliderRingCourse_IsNotStartedByAnUnrelatedPad()
    {
        Assert.Null(GliderRingCourseDef.FindForPad(448, new Vector3(1000f, 1000f, 500f)));
        Assert.Null(GliderRingCourseDef.FindForPad(1030, new Vector3(-251.89f, -339.07f, 472.70f)));
    }

    // BUG-0071: flying the course through its last ring is what finishes it.
    [Fact]
    public void GliderRingCourse_SpawnsARingPerCheckpoint_AndCompletesOnTheLastOne()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);

        var character = new CharacterEntity(shard, 10201, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var course = GliderRingCourseDef.FindForMission(471);
        Assert.NotNull(course);

        var entitiesBefore = shard.Entities.Count;
        var encounter = new GliderRingCourse(shard, 90001, player, course);

        // One visual per ring, plus the destination trigger.
        Assert.Equal(entitiesBefore + course.Rings.Length + 1, shard.Entities.Count);
        Assert.Equal(0, encounter.RingsPassed);
        Assert.False(encounter.Finished);

        var rings = shard.Entities.Values
            .OfType<GameServer.Entities.AreaVisualData.AreaVisualDataEntity>()
            .Where(e => course.Rings.Any(r => Vector3.Distance(r, e.Position) < 0.01f))
            .OrderBy(e => Array.FindIndex(course.Rings, r => Vector3.Distance(r, e.Position) < 0.01f))
            .ToList();

        Assert.Equal(course.Rings.Length, rings.Count);

        for (var i = 0; i < rings.Count; i++)
        {
            encounter.OnProximity(rings[i], player);
            Assert.Equal(i + 1, encounter.RingsPassed);
        }

        Assert.True(encounter.Finished, "Passing the final ring must complete the course");
    }

    private static Vector3 HorizontalDirection(Vector3 from, Vector3 to)
    {
        return Vector3.Normalize(new Vector3(to.X - from.X, to.Y - from.Y, 0f));
    }

    private static float SignedDistanceAlong(Vector3 point, Vector3 origin, Vector3 axis)
    {
        return Vector3.Dot(new Vector3(point.X - origin.X, point.Y - origin.Y, 0f), axis);
    }
}

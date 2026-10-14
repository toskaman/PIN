using System.Collections.Generic;
using System.Numerics;

namespace GameServer.StaticDB.Records.customdata.Encounters;

/// <summary>
/// PIN RECONSTRUCTION (BUG-0071): definition of a glider ring course - the sequence of rings a
/// player must fly through after launching from a glider pad.
///
/// Provenance of the New Eden NPE course (mission 471, "Use a Glider to reach the Mountain Base"):
/// the two endpoints are authentic, read out of the shipped client SDB's own mission waypoints -
/// objective 0 ("Use the Glider Pad") carries waypoint 693 at (-251.89, -339.07, 472.70), and the
/// follow-up mission 472 objective "Enter the Mountain Base" carries waypoint 709 at
/// (-626.01, -517.38, 417.61). The client SDB does NOT contain the individual ring positions: the
/// "Fly Through the Rings to the Mountain Base" objective has waypoint id 0, because in the original
/// game the rings were spawned by server-side mission script that this reconstruction does not have.
/// The intermediate ring positions below are therefore an approximation: they interpolate between
/// the two authentic endpoints along a shallow glide arc (a short climb off the pad, then a steady
/// descent). Ring radius is deliberately generous so the course is forgiving of the exact line.
/// </summary>
public class GliderRingCourseDef
{
    public uint MissionId { get; set; }

    public uint ZoneId { get; set; }

    public string Comment { get; set; } = string.Empty;

    /// <summary>Glider pad that launches this course. Used to match a pad interaction to a course.</summary>
    public Vector3 PadPosition { get; set; }

    /// <summary>Where the course ends - reaching it also completes the course (see GliderRingCourse).</summary>
    public Vector3 Destination { get; set; }

    public Vector3[] Rings { get; set; } = [];

    public uint TimeLimitMs { get; set; } = 180_000;

    /// <summary>Radius, in metres, within which a ring counts as flown through.</summary>
    public uint RingRadius { get; set; } = 14;

    private static readonly List<GliderRingCourseDef> Courses =
    [
        new GliderRingCourseDef
        {
            MissionId = 471,
            ZoneId = 448,
            Comment = "NPE: Verides Station glider pad -> Mountain Base",
            PadPosition = new Vector3(-251.89f, -339.07f, 472.70f),
            Destination = new Vector3(-626.01f, -517.38f, 417.61f),
            Rings =
            [
                new Vector3(-308.01f, -365.82f, 497.0f),
                new Vector3(-364.13f, -392.56f, 491.0f),
                new Vector3(-420.25f, -419.31f, 477.0f),
                new Vector3(-476.36f, -446.06f, 461.0f),
                new Vector3(-532.48f, -472.80f, 444.0f),
                new Vector3(-588.60f, -499.55f, 428.0f)
            ],
            TimeLimitMs = 180_000,
            RingRadius = 16
        }
    ];

    /// <summary>
    /// Finds the ring course launched by the glider pad at <paramref name="padPosition"/>, if any.
    /// </summary>
    public static GliderRingCourseDef FindForPad(uint zoneId, Vector3 padPosition, float matchRadius = 40f)
    {
        GliderRingCourseDef best = null;
        var bestDistance = matchRadius;

        foreach (var course in Courses)
        {
            if (course.ZoneId != zoneId)
            {
                continue;
            }

            var distance = Vector3.Distance(course.PadPosition, padPosition);
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = course;
            }
        }

        return best;
    }

    public static GliderRingCourseDef FindForMission(uint missionId)
    {
        foreach (var course in Courses)
        {
            if (course.MissionId == missionId)
            {
                return course;
            }
        }

        return null;
    }
}

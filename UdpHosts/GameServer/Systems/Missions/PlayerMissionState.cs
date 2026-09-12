using System.Collections.Concurrent;

namespace GameServer.Systems.Missions;

public class PlayerMissionState
{
    public uint MissionId { get; set; }
    public byte Status { get; set; } // 1 = available, 2 = engaged, 3 = completed, 4 = failed/aborted
    public ConcurrentDictionary<uint, ObjectiveProgress> Objectives { get; } = new();
}

public class ObjectiveProgress
{
    public uint ObjectiveIdx { get; set; }
    public uint WaypointId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ProgressText { get; set; } = string.Empty;
    public byte Status { get; set; } = 1; // 1 = active, 2 = completed
    public float Percentage { get; set; }
    public uint CurrentCount { get; set; }
    public uint TargetCount { get; set; } = 1;
}

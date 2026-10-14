using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace GameServer.Systems.Missions;

public class PlayerMissionState
{
    public uint MissionId { get; set; }
    public byte Status { get; set; } // 1 = available, 2 = engaged, 3 = completed, 4 = failed/aborted
    public uint CurrentStageOrder { get; set; }
    public uint MaxStageOrder { get; set; }
    public byte? ActiveMapMarkerIndex { get; set; }
    public bool InstanceEncounterWon { get; set; }
    public int InstanceEncounterVictoryVersion { get; set; }

    /// <summary>UTC ms when the mission was engaged; UI events from the action that activated it must not advance it.</summary>
    public long ActivatedAtMs { get; set; }
    public ConcurrentDictionary<uint, ObjectiveProgress> Objectives { get; } = new();

    public IEnumerable<ObjectiveProgress> GetCurrentStageObjectives()
    {
        return Objectives.Values.Where(o => o.Order == CurrentStageOrder);
    }

    public bool IsCurrentStageComplete()
    {
        var current = GetCurrentStageObjectives().ToList();
        return current.Count > 0 && current.All(o => o.Status == 2);
    }
}

public class ObjectiveProgress
{
    public uint ObjectiveIdx { get; set; }
    public uint WaypointId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ProgressText { get; set; } = string.Empty;
    public uint Order { get; set; }
    public byte HasUiPopup { get; set; }
    public byte ShowSINTrail { get; set; }
    public byte Status { get; set; } = 1; // 0 = pending/locked, 1 = active, 2 = completed, 3 = failed
    public float Percentage { get; set; }
    public uint CurrentCount { get; set; }
    public uint TargetCount { get; set; } = 1;
}

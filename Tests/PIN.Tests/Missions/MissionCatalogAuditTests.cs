using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB;
using GameServer.Systems.Missions;
using PIN.Tests.Audit;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>
/// Round 8 (2026-09-29): classifies every objective of every playable prod-1962 mission by the server mechanism that
/// can complete it, and writes the matrix used by research/testing/MISSION_AUDIT_20260929.md.
/// </summary>
[Collection("StaticDB")]
public sealed class MissionCatalogAuditTests
{
    public MissionCatalogAuditTests()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
    }

    internal static string Classify(ObjectiveProgress obj)
    {
        if (MissionService.IsInternalScriptObjective(obj))
        {
            return "internal";
        }

        if (MissionService.IsDefendObjective(obj.Title))
        {
            return "defend-timer";
        }

        if (MissionService.IsKillObjective(obj.Title) || MissionService.IsKillObjective(obj.Description))
        {
            return MissionService.IsKillObjective(obj.Title) ? "kill" : "kill(desc-only)";
        }

        if (obj.WaypointId > 0 && !MissionService.IsNonProximityObjective(obj.Title, obj.Description))
        {
            return SDBInterface.GetMissionWaypoint(obj.WaypointId) != null ? "waypoint" : "waypoint(missing)";
        }

        var t = (obj.Title + " " + obj.Description).ToLowerInvariant();
        string[] ui = ["jump", "glider", "ring", "thumper", "calldown", "vehicle", "lgv", "ride", "motor pool", "printer", "craft", "fabricat", "resupply", "ammo",
            "server", "core", "relay", "antenna", "uplink", "tower", "interface", "garage", "unlock", "equip", "perk", "job board", "interact", "terminal", "press 'e'"];
        var hit = ui.FirstOrDefault(t.Contains);
        return hit != null ? "ui:" + hit : "NONE";
    }

    [Fact]
    public void WriteMissionAuditMatrix()
    {
        var chains = SDBInterface.GetAllMissionChains()?.SelectMany(c => c.Value.Select(m => (m.MissionId, Src: "chain" + c.Key))) ?? [];
        var golden = new uint[] { 124, 126, 127, 128, 129, 132 }.SelectMany(c => SDBInterface.GetGoldenPath(c).Select(g => (g.MissionId, Src: "golden" + c)));
        var source = chains.Concat(golden).Concat(MissionService.CopacabanaTutorialMissionChain.Select(m => (MissionId: m, Src: "tutorial")))
            .GroupBy(x => x.MissionId).ToDictionary(g => g.Key, g => string.Join(",", g.Select(x => x.Src).Distinct()));

        var sb = new StringBuilder();
        sb.AppendLine("mission\tcategory\tfrequency\tsource\tsdb_rewards\tobjectives\tstages\tmechanisms\tstuck");
        var rows = new StringBuilder();
        rows.AppendLine("mission\torder\twaypoint\tmechanism\ttitle\tdescription");
        foreach (var m in SDBInterface.GetMissions().Where(m => m.IsAchievement == 0).OrderBy(m => m.Id))
        {
            var objs = SDBInterface.GetMissionObjectives(m.Id).OrderBy(o => o.Order).ToList();
            var mech = new List<string>();
            int stuck = 0;
            foreach (var o in objs)
            {
                var p = new ObjectiveProgress { Title = o.Name ?? string.Empty, Description = o.Description ?? string.Empty, WaypointId = o.WaypointId, HasUiPopup = o.HasUiPopup, Order = o.Order };
                var c = Classify(p);
                mech.Add(c);
                if (c == "NONE" || c == "waypoint(missing)")
                {
                    stuck++;
                }

                rows.AppendLine($"{m.Id}\t{o.Order}\t{o.WaypointId}\t{c}\t{Clean(o.Name)}\t{Clean(o.Description)}");
            }

            sb.AppendLine($"{m.Id}\t{m.Category}\t{m.Frequency}\t{source.GetValueOrDefault(m.Id, "")}\t{SDBInterface.GetMissionRewards(m.Id).Count}\t{objs.Count}\t{objs.Select(o => o.Order).Distinct().Count()}\t{string.Join(",", mech.GroupBy(x => x).Select(g => g.Key + "x" + g.Count()))}\t{stuck}");
        }

        var dir = Path.Combine(Path.GetTempPath(), "pin-mission-audit");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "missions.tsv"), sb.ToString());
        File.WriteAllText(Path.Combine(dir, "objectives.tsv"), rows.ToString());
    }

    [Fact]
    public void Round8_EngineRules_CountsLevelsAndProgressionFilter()
    {
        Assert.Equal(5u, MissionService.ParseObjectiveCount("Kill 5 Chosen Grunts"));
        Assert.Equal(15u, MissionService.ParseObjectiveCount("Defeat 15 Chosen"));
        Assert.Null(MissionService.ParseObjectiveCount("Complete {38504}/{38503} encounters"));
        Assert.Equal(2500u, MissionService.ParseObjectiveCount("Kill 2,500 Melding Creatures"));

        var gate = new ObjectiveProgress { Title = "Reach Level Req (30)", Description = "Explore ARES Jobs and Response Requests to Reach Level 30" };
        Assert.False(MissionService.IsInternalScriptObjective(gate)); // level 1 player
        Assert.True(MissionService.IsInternalScriptObjective(new ObjectiveProgress { Title = "Dialog Delay", Description = "Wait for Aero's Waypoint" }));

        Assert.False(MissionService.IsAutoProgressionCandidate(SDBInterface.GetMission(941)!)); // bounty
        Assert.False(MissionService.IsAutoProgressionCandidate(SDBInterface.GetMission(239)!)); // daily
        Assert.False(MissionService.IsAutoProgressionCandidate(SDBInterface.GetMission(814)!)); // test_mission
        Assert.True(MissionService.IsAutoProgressionCandidate(SDBInterface.GetMission(815)!));  // golden path
    }

    [Fact]
    public void Round9_DailyChallenges_RotateFiveDailyMissions()
    {
        var day1 = MissionService.GetDailyChallengeIds(new System.DateTime(2026, 9, 29, 12, 0, 0, System.DateTimeKind.Utc));
        var day2 = MissionService.GetDailyChallengeIds(new System.DateTime(2026, 9, 30, 12, 0, 0, System.DateTimeKind.Utc));
        Assert.Equal(MissionService.DailyChallengeCount, day1.Count);
        Assert.All(day1, id => Assert.Equal((byte)3, SDBInterface.GetMission(id)!.Frequency));
        Assert.NotEqual(day1, day2);
    }

    private static string Clean(string s) => (s ?? string.Empty).Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
}

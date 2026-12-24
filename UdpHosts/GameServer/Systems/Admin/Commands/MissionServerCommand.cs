using System;
using System.Linq;
using GameServer.StaticDB;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Manage active and available missions", "mission [complete|advance|next|abort|list|<id>]", "mission", "missions")]
public class MissionServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var player = context.SourcePlayer;
        if (player?.CharacterEntity == null)
        {
            SourceFeedback("Player character required for mission command.", context);
            return;
        }

        var missions = context.Shard.Missions;
        if (missions == null)
        {
            SourceFeedback("Mission system not available on this shard.", context);
            return;
        }

        if (parameters.Length == 0)
        {
            // Display current active mission status
            var activeId = player.CharacterEntity.ActiveMissionId;
            if (activeId == 0)
            {
                SourceFeedback("[MISSION] No active mission. Type '/mission next' to get one.", context);
                return;
            }

            var state = missions.GetPlayerMission(player.PlayerId, activeId);
            var mDef = SDBInterface.GetMission(activeId);
            SourceFeedback($"[MISSION] Active: {activeId} (NameId: {mDef?.LocalizedNameId}) | Stage {state?.CurrentStageOrder}/{state?.MaxStageOrder}", context);
            if (state != null)
            {
                foreach (var obj in state.Objectives.Values.OrderBy(o => o.ObjectiveIdx))
                {
                    string statusStr = obj.Status switch
                    {
                        1 => "[ACTIVE]",
                        2 => "[DONE]",
                        _ => "[LOCKED]"
                    };
                    SourceFeedback($"  {statusStr} Obj {obj.ObjectiveIdx}: {obj.Title} ({obj.CurrentCount}/{obj.TargetCount})", context);
                }
            }
            return;
        }

        var subCmd = parameters[0].ToLowerInvariant();
        switch (subCmd)
        {
            case "complete":
                var currentActive = player.CharacterEntity.ActiveMissionId;
                if (currentActive == 0)
                {
                    SourceFeedback("[MISSION] No active mission to complete.", context);
                    return;
                }
                missions.CompleteMission(player, currentActive);
                SourceFeedback($"[MISSION] Mission {currentActive} completed.", context);
                break;

            case "advance":
                var activeForAdvance = player.CharacterEntity.ActiveMissionId;
                if (activeForAdvance == 0)
                {
                    SourceFeedback("[MISSION] No active mission to advance.", context);
                    return;
                }
                var activeState = missions.GetPlayerMission(player.PlayerId, activeForAdvance);
                var activeObj = activeState?.Objectives.Values.FirstOrDefault(o => o.Status == 1 && o.Order == activeState.CurrentStageOrder);
                if (activeObj != null)
                {
                    missions.AdvanceObjective(player, activeForAdvance, activeObj.ObjectiveIdx, 1);
                    SourceFeedback($"[MISSION] Objective {activeObj.ObjectiveIdx} advanced: {activeObj.Title} ({activeObj.CurrentCount + 1}/{activeObj.TargetCount})", context);
                }
                else
                {
                    SourceFeedback("[MISSION] No active objective to advance.", context);
                }
                break;

            case "next":
                var nextMissionId = missions.FindNextAvailableMission(player);
                if (nextMissionId.HasValue)
                {
                    missions.ActivateMission(player, nextMissionId.Value);
                    SourceFeedback($"[MISSION] New active mission: {nextMissionId.Value}", context);
                }
                else
                {
                    SourceFeedback("[MISSION] You have already completed every mission available at your level.", context);
                }
                break;

            case "abort":
                var activeToAbort = player.CharacterEntity.ActiveMissionId;
                if (activeToAbort == 0)
                {
                    SourceFeedback("[MISSION] No active mission to abandon.", context);
                    return;
                }
                missions.AbortMission(player, activeToAbort);
                SourceFeedback($"[MISSION] Mission {activeToAbort} abandoned.", context);
                break;

            case "list":
                var completed = player.CharacterEntity.CompletedMissions;
                var available = SDBInterface.GetMissions()
                    .Where(m => m.IsAchievement == 0 && !completed.Contains(m.Id) && m.Id != player.CharacterEntity.ActiveMissionId)
                    .Take(5)
                    .ToList();
                SourceFeedback($"[MISSION] Next available missions not done yet ({available.Count}):", context);
                foreach (var av in available)
                {
                    SourceFeedback($"  - Mission {av.Id} (NameId: {av.LocalizedNameId}, Points: {av.Points})", context);
                }
                break;

            default:
                if (uint.TryParse(parameters[0], out uint targetMissionId))
                {
                    var targetDef = SDBInterface.GetMission(targetMissionId);
                    if (targetDef == null)
                    {
                        SourceFeedback($"[MISSION] Mission ID {targetMissionId} not found in the database.", context);
                        return;
                    }
                    missions.ActivateMission(player, targetMissionId);
                    SourceFeedback($"[MISSION] Mission {targetMissionId} activated.", context);
                }
                else
                {
                    SourceFeedback("[MISSION] Unknown command. Usage: /mission [complete|advance|next|abort|list|<id>]", context);
                }
                break;
        }
    }
}

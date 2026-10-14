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
                SourceFeedback("[MISSION] Aucune mission active. Tapez '/mission next' pour en recevoir une.", context);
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
                        2 => "[TERMINE]",
                        _ => "[VERROUILLE]"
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
                    SourceFeedback("[MISSION] Aucune mission active a completer.", context);
                    return;
                }
                missions.CompleteMission(player, currentActive);
                SourceFeedback($"[MISSION] Mission {currentActive} completee avec succes !", context);
                break;

            case "advance":
                var activeForAdvance = player.CharacterEntity.ActiveMissionId;
                if (activeForAdvance == 0)
                {
                    SourceFeedback("[MISSION] Aucune mission active a faire progresser.", context);
                    return;
                }
                var activeState = missions.GetPlayerMission(player.PlayerId, activeForAdvance);
                var activeObj = activeState?.Objectives.Values.FirstOrDefault(o => o.Status == 1 && o.Order == activeState.CurrentStageOrder);
                if (activeObj != null)
                {
                    missions.AdvanceObjective(player, activeForAdvance, activeObj.ObjectiveIdx, 1);
                    SourceFeedback($"[MISSION] Objectif {activeObj.ObjectiveIdx} progresse : {activeObj.Title} ({activeObj.CurrentCount + 1}/{activeObj.TargetCount})", context);
                }
                else
                {
                    SourceFeedback("[MISSION] Aucun objectif actif trouve a faire progresser.", context);
                }
                break;

            case "next":
                var nextMissionId = missions.FindNextAvailableMission(player);
                if (nextMissionId.HasValue)
                {
                    missions.ActivateMission(player, nextMissionId.Value);
                    SourceFeedback($"[MISSION] Nouvelle mission active attribuee : {nextMissionId.Value}", context);
                }
                else
                {
                    SourceFeedback("[MISSION] Toutes les missions disponibles pour votre niveau ont deja ete realisees.", context);
                }
                break;

            case "abort":
                var activeToAbort = player.CharacterEntity.ActiveMissionId;
                if (activeToAbort == 0)
                {
                    SourceFeedback("[MISSION] Aucune mission active a abandonner.", context);
                    return;
                }
                missions.AbortMission(player, activeToAbort);
                SourceFeedback($"[MISSION] Mission {activeToAbort} abandonnee.", context);
                break;

            case "list":
                var completed = player.CharacterEntity.CompletedMissions;
                var available = SDBInterface.GetMissions()
                    .Where(m => m.IsAchievement == 0 && !completed.Contains(m.Id) && m.Id != player.CharacterEntity.ActiveMissionId)
                    .Take(5)
                    .ToList();
                SourceFeedback($"[MISSION] Prochaines missions disponibles non faites ({available.Count}) :", context);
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
                        SourceFeedback($"[MISSION] Mission ID {targetMissionId} introuvable dans la base de donnees.", context);
                        return;
                    }
                    missions.ActivateMission(player, targetMissionId);
                    SourceFeedback($"[MISSION] Mission {targetMissionId} activee !", context);
                }
                else
                {
                    SourceFeedback("[MISSION] Commande inconnue. Utilisation: /mission [complete|advance|next|abort|list|<id>]", context);
                }
                break;
        }
    }
}

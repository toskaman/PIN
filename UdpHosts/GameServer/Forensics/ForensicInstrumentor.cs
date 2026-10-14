using System;
using System.Collections.Generic;
using System.Numerics;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.Forensics;

namespace GameServer.Forensics;

/// <summary>
/// ForensicInstrumentor — server-side integration layer for Forensic Debugger 2.0.
///
/// Provides snapshot capture from live CharacterEntity/IShard objects.
/// Also provides the AI-readable "explain" API (spec §70–73).
///
/// DEVELOPMENT/TEST ONLY. Always check ForensicDebugger.Instance.Enabled before calling
/// any capture method that would generate significant I/O.
/// </summary>
public static class ForensicInstrumentor
{
    private static ForensicDebugger Debugger => ForensicDebugger.Instance;

    // ── Player snapshot capture (§9) ─────────────────────────────────────────

    /// <summary>Captures a semantic PlayerSnapshot from a live CharacterEntity.</summary>
    public static PlayerSnapshot? CapturePlayer(CharacterEntity? character, IShard? shard)
    {
        if (character == null) return null;

        var player = character.Player as INetworkPlayer;
        var combat = character.Character_CombatController;

        bool gliderPerm = false;
        bool movPerm = false;
        bool jetpackPerm = false;

        if (character.CurrentPermissions != null)
        {
            character.CurrentPermissions.TryGetValue(
                PermissionFlagsData.CharacterPermissionFlags.glider, out gliderPerm);
            character.CurrentPermissions.TryGetValue(
                PermissionFlagsData.CharacterPermissionFlags.movement, out movPerm);
            character.CurrentPermissions.TryGetValue(
                PermissionFlagsData.CharacterPermissionFlags.jetpack, out jetpackPerm);
        }

        var gliderProfileId = combat?.GliderProfileIdProp ?? 0;
        var gliderActive = gliderProfileId != 0 || gliderPerm;

        // Resolve active mission from IMissionService.GetPlayerMissions
        // Status == 2 means Active (per MissionService.cs line 122)
        uint activeMissionId = 0;
        string missionState = "Unknown";
        if (shard?.Missions != null && player != null)
        {
            var missions = shard.Missions.GetPlayerMissions(player.PlayerId);
            foreach (var ms in missions)
            {
                if (ms.Status == 2) // 2 = Active
                {
                    activeMissionId = ms.MissionId;
                    missionState = "Active";
                    break;
                }
            }
        }

        return new PlayerSnapshot
        {
            PlayerId = player?.PlayerId ?? 0,
            CharacterId = character.EntityId,
            ZoneId = shard?.ZoneId ?? 0,
            Position = character.Position,
            Velocity = character.Velocity,
            MovementState = character.MovementStateContainer?.Movestate.ToString() ?? "Unknown",
            Alive = character.Alive,
            GliderActive = gliderActive,
            GliderProfileId = gliderProfileId,
            MovementPermission = movPerm,
            GliderPermission = gliderPerm,
            JetpackPermission = jetpackPerm,
            CurrentHealth = character.CurrentHealth,
            MaxHealth = character.MaxHealth.Value,
            PlayerStatus = player?.Status.ToString() ?? "Unknown",
            IsAirborne = character.IsAirborne,
            ActiveMissionId = activeMissionId,
            MissionState = missionState
        };
    }

    /// <summary>Captures a ZoneSnapshot from the current shard.</summary>
    public static ZoneSnapshot? CaptureZone(IShard? shard)
    {
        if (shard == null) return null;

        var entities = shard.Entities; // IDictionary<ulong, IEntity>
        int npcCount = 0, enemyCount = 0, spawnerCount = 0, interactiveCount = 0, playerCount = 0;

        foreach (var entity in entities.Values)
        {
            switch (entity)
            {
                case CharacterEntity ce when ce.IsPlayerControlled: playerCount++; break;
                case CharacterEntity: npcCount++; break;
                case Entities.Deployable.DeployableEntity: interactiveCount++; break;
                default:
                    var typeName = entity.GetType().Name;
                    if (typeName.IndexOf("Spawner", StringComparison.OrdinalIgnoreCase) >= 0) spawnerCount++;
                    else if (typeName.IndexOf("Npc", StringComparison.OrdinalIgnoreCase) >= 0) npcCount++;
                    break;
            }
        }

        return new ZoneSnapshot
        {
            ZoneId = shard.ZoneId,
            ZoneName = $"Zone{shard.ZoneId}",
            EntityCount = entities.Count,
            NpcCount = npcCount,
            EnemyCount = enemyCount,
            SpawnerCount = spawnerCount,
            InteractiveCount = interactiveCount,
            PlayerCount = playerCount
        };
    }

    // ── Glider forensics instrumentation (§46, §47) ──────────────────────────

    public static void OnGliderLaunch(CharacterEntity character, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("Glider", $"GLIDER_LAUNCH entity={character.EntityId} pos={character.Position}",
            ForensicSeverity.Info,
            playerId: (character.Player as INetworkPlayer)?.PlayerId ?? 0,
            characterId: character.EntityId,
            zoneId: shard.ZoneId,
            trace: trace, step: step,
            data: new Dictionary<string, object?>
            {
                ["gliderProfileId"] = character.Character_CombatController?.GliderProfileIdProp,
                ["gliderActivationTime"] = character.GliderActivationTime,
                ["position"] = character.Position.ToString()
            });
    }

    public static void OnGliderLand(CharacterEntity character, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        if (!Debugger.Enabled) return;

        bool movPerm = false;
        character.CurrentPermissions?.TryGetValue(
            PermissionFlagsData.CharacterPermissionFlags.movement, out movPerm);

        Debugger.Record("Glider", $"GLIDER_LAND entity={character.EntityId} movementRestored={movPerm}",
            movPerm ? ForensicSeverity.Info : ForensicSeverity.Warning,
            playerId: (character.Player as INetworkPlayer)?.PlayerId ?? 0,
            characterId: character.EntityId,
            zoneId: shard.ZoneId,
            trace: trace, step: step,
            data: new Dictionary<string, object?>
            {
                ["movementPermission"] = movPerm,
                ["gliderProfileId"] = character.Character_CombatController?.GliderProfileIdProp,
                ["movestate"] = character.MovementStateContainer?.Movestate.ToString()
            });

        // Invariant: after landing, movement must be restored
        var snap = CapturePlayer(character, shard);
        if (snap != null)
        {
            Debugger.Invariants.Check(
                "GLIDER_LANDING_RESTORES_MOVEMENT",
                movPerm,
                "movementPermission=true after glider land",
                $"movementPermission={movPerm}",
                trace, step);
        }
    }

    // ── Mission forensics instrumentation (§32) ──────────────────────────────

    public static void OnMissionActivate(uint missionId, CharacterEntity character, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("Mission", $"MISSION_ACTIVATE missionId={missionId} entity={character.EntityId}",
            ForensicSeverity.Info,
            playerId: (character.Player as INetworkPlayer)?.PlayerId ?? 0,
            characterId: character.EntityId,
            zoneId: shard.ZoneId,
            trace: trace, step: step,
            data: new Dictionary<string, object?> { ["missionId"] = missionId });
    }

    public static void OnMissionComplete(uint missionId, CharacterEntity character, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("Mission", $"MISSION_COMPLETE missionId={missionId} entity={character.EntityId}",
            ForensicSeverity.Info,
            playerId: (character.Player as INetworkPlayer)?.PlayerId ?? 0,
            characterId: character.EntityId,
            zoneId: shard.ZoneId,
            trace: trace, step: step,
            data: new Dictionary<string, object?> { ["missionId"] = missionId });
    }

    public static void OnObjectiveProgress(uint missionId, string objectiveTitle, int progress, int target,
        CharacterEntity character, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("Mission", $"OBJECTIVE_PROGRESS '{objectiveTitle}' {progress}/{target}",
            ForensicSeverity.Info,
            playerId: (character.Player as INetworkPlayer)?.PlayerId ?? 0,
            zoneId: shard.ZoneId,
            trace: trace, step: step,
            data: new Dictionary<string, object?>
            {
                ["missionId"] = missionId,
                ["objective"] = objectiveTitle,
                ["progress"] = progress,
                ["target"] = target
            });
    }

    // ── Player lifecycle instrumentation (§29) ───────────────────────────────

    public static void OnPlayerReady(INetworkPlayer player, IShard shard,
        TraceId? trace = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("PlayerLifecycle", $"PLAYER_READY playerId={player.PlayerId}",
            ForensicSeverity.Info,
            playerId: player.PlayerId,
            zoneId: shard.ZoneId,
            trace: trace,
            data: new Dictionary<string, object?>
            {
                ["status"] = player.Status.ToString(),
                ["characterId"] = player.CharacterId,
                ["zone"] = shard.ZoneId
            });
    }

    public static void OnPlayerDisconnect(INetworkPlayer player,
        TraceId? trace = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("PlayerLifecycle", $"PLAYER_DISCONNECT playerId={player.PlayerId}",
            ForensicSeverity.Info,
            playerId: player.PlayerId,
            trace: trace);
    }

    // ── Combat forensics instrumentation (§41) ───────────────────────────────

    public static void OnDamageDealt(ulong attackerId, ulong targetId, float damage, bool isCrit,
        string weaponOrAbility, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("Combat", $"DAMAGE {weaponOrAbility}: {damage:F0}{(isCrit ? " CRIT" : "")} attacker={attackerId} target={targetId}",
            ForensicSeverity.Info,
            zoneId: shard.ZoneId,
            trace: trace, step: step,
            data: new Dictionary<string, object?>
            {
                ["attacker"] = attackerId, ["target"] = targetId,
                ["damage"] = damage, ["isCrit"] = isCrit, ["weapon"] = weaponOrAbility
            });
    }

    public static void OnEntityDeath(ulong entityId, string entityType, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("Combat", $"ENTITY_DEATH {entityType} id={entityId}",
            ForensicSeverity.Info,
            zoneId: shard.ZoneId,
            trace: trace, step: step,
            data: new Dictionary<string, object?> { ["entityId"] = entityId, ["type"] = entityType });
    }

    // ── AI forensics instrumentation (§16, §18) ──────────────────────────────

    public static void OnNpcAiStateChange(ulong npcId, string fromState, string toState, IShard shard,
        TraceId? trace = null)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("NpcAI", $"AI_STATE_CHANGE npc={npcId}: {fromState} → {toState}",
            ForensicSeverity.Info,
            zoneId: shard.ZoneId,
            trace: trace,
            data: new Dictionary<string, object?>
            {
                ["npcId"] = npcId, ["from"] = fromState, ["to"] = toState
            });
    }

    public static void OnNpcStuck(ulong npcId, float stuckSeconds, Vector3 position, IShard shard)
    {
        if (!Debugger.Enabled) return;

        Debugger.Record("NpcAI", $"NPC_STUCK npc={npcId} for {stuckSeconds:F1}s at {position}",
            ForensicSeverity.Warning,
            zoneId: shard.ZoneId,
            data: new Dictionary<string, object?>
            {
                ["npcId"] = npcId, ["stuckSeconds"] = stuckSeconds, ["position"] = position.ToString()
            });
    }

    // ── AI-readable explain API (§70–73) ─────────────────────────────────────

    public static string ExplainMovementFailure(CharacterEntity? character, IShard? shard)
    {
        var snap = CapturePlayer(character, shard);
        if (snap == null) return "Character not found.";
        return Debugger.ExplainMovementFailure(snap);
    }

    public static string ExplainGliderFailure(PlayerSnapshot? before, CharacterEntity? characterAfter, IShard? shard)
    {
        var after = CapturePlayer(characterAfter, shard);
        if (before == null || after == null)
            return "Cannot explain: missing before or after snapshot.";
        return Debugger.ExplainGliderFailure(before, after);
    }

    // ── Silent desync detector (§37) ─────────────────────────────────────────

    /// <summary>Checks if server position and client-reported position diverge excessively.</summary>
    public static bool DetectPositionDesync(
        Vector3 serverPos, Vector3 clientPos,
        float thresholdMeters,
        ulong playerId, IShard shard,
        TraceId? trace = null, StepId? step = null)
    {
        var distance = Vector3.Distance(serverPos, clientPos);
        if (distance <= thresholdMeters) return false;

        if (Debugger.Enabled)
        {
            Debugger.Record("Desync",
                $"POSITION_DESYNC playerId={playerId} server={serverPos} client={clientPos} dist={distance:F1}m",
                ForensicSeverity.Warning,
                playerId: playerId, zoneId: shard.ZoneId,
                trace: trace, step: step,
                data: new Dictionary<string, object?>
                {
                    ["serverPos"] = serverPos.ToString(),
                    ["clientPos"] = clientPos.ToString(),
                    ["distance"] = distance
                });
        }

        return true;
    }
}

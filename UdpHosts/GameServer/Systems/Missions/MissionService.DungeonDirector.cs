using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.StaticDB;

namespace GameServer.Systems.Missions;

/// <summary>
/// Round 22l (APPROXIMATION, see research/APPROXIMATION_REGISTER.md): the retail instance scripts of some story
/// dungeons were never published, so their combat/console steps had no content and the campaign blocked there.
/// This director gives those steps playable content built from the SDB objective rows and waypoints:
/// fight steps spawn a hostile group at the step's waypoint (or the previous one) and complete when the group
/// is dead; console/debris/no-waypoint steps complete on reaching their waypoint. Enemy choices are stand-ins.
/// </summary>
public partial class MissionService
{
    internal enum DirectedStepKind
    {
        Fight,
        Reach,
        Timed,
    }

    /// <summary>AnchorWaypoint 0 + AnchorPosition null = around the player. Timed steps complete after Seconds.</summary>
    internal sealed record DirectedStep(DirectedStepKind Kind, uint AnchorWaypoint, uint[] MonsterIds, int Count, float Seconds = 0, Vector3? AnchorPosition = null);

    // Razorwind forces (human) have no SDB faction of their own: bandit humanoids stand in.
    private static readonly uint[] RazorwindSquad = [1228, 1231, 1232];
    private static readonly uint[] RazorwindTurrets = [1063];
    private static readonly uint[] RazorwindAssassins = [1477];
    private static readonly uint[] ChosenAssault = [1196, 543];
    private static readonly Vector3 BathshebaArena = new(-576f, -932f, 418f); // M02 boss arena (EncounterManager)
    private static readonly Vector3 ThumpDumpLift = new(389f, -1336f, 508f); // M09 boss arena (EncounterManager)

    internal static readonly Dictionary<uint, Dictionary<uint, DirectedStep>> DirectedDungeons = new()
    {
        [838] = new()
        {
            [5] = new(DirectedStepKind.Fight, 749, RazorwindSquad, 4),
            [7] = new(DirectedStepKind.Fight, 750, RazorwindSquad, 5),
            [9] = new(DirectedStepKind.Fight, 752, RazorwindSquad, 5),
            [12] = new(DirectedStepKind.Fight, 755, RazorwindTurrets, 3),
            [14] = new(DirectedStepKind.Fight, 757, RazorwindAssassins, 4),
            [15] = new(DirectedStepKind.Reach, 758, [], 0),
            [16] = new(DirectedStepKind.Reach, 759, [], 0),
            [17] = new(DirectedStepKind.Reach, 760, [], 0),
            [18] = new(DirectedStepKind.Reach, 760, [], 0),
            [21] = new(DirectedStepKind.Reach, 771, [], 0),
        },

        // M09 Taken: the SDB rows carry no waypoint at all.
        // NPE 472 "Retake the SIN Server Core": "Investigate Root of Chosen Disturbance" has no waypoint in the
        // SDB; it completes on reaching the Mountain Base entrance (the next row's waypoint 709).
        [472] = new()
        {
            [1] = new(DirectedStepKind.Reach, 709, [], 0),
        },

        // NPE 474 "Investigate the Melding Signature": "Find the Signature Source and Destroy it" has no waypoint and
        // no named target; any kill anywhere used to complete it. The source is a melded group at the signature
        // site, next to Fuller's LGV (waypoint 614, the following row). APPROXIMATION: retail script unpublished.
        [474] = new()
        {
            [1] = new(DirectedStepKind.Fight, 614, [270, 538], 4),
        },

        // 508 "Defeat Executioner" (waypoint 690): open-world boss step; kill credit excludes the Executioner by name,
        // so the boss itself (monster 2332) is spawned at its waypoint and the step completes when it dies.
        [508] = new()
        {
            [18] = new(DirectedStepKind.Fight, 690, [2332], 1),
        },

        // M02 Bathsheba (zone 1104, BUG-0109, APPROXIMATION): no SDB waypoint and no turret-placement script
        // survive. Briefing/turret rows are timed, the defence and blast-door rows are Chosen assaults around the
        // player, and the closing kill row is the zone's Siege Walker (543) at its arena.
        [817] = new()
        {
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [4] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [5] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [6] = new(DirectedStepKind.Timed, 0, [], 0, 10),
            [7] = new(DirectedStepKind.Fight, 0, ChosenAssault, 5),
            [8] = new(DirectedStepKind.Fight, 0, ChosenAssault, 6),
            [9] = new(DirectedStepKind.Fight, 0, [543], 1, 0, BathshebaArena),
            [10] = new(DirectedStepKind.Timed, 0, [], 0, 3),
        },

        // M04 Razorwind (zone 1102, BUG-0110, APPROXIMATION): only the breach-charge row keeps a waypoint (727).
        // Repulsor/rally/cinematic rows are timed, the turret core and the base assault are Chosen fights.
        [743] = new()
        {
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [4] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [5] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [6] = new(DirectedStepKind.Fight, 0, ChosenAssault, 4),
            [7] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [8] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [9] = new(DirectedStepKind.Timed, 0, [], 0, 3),
            [10] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [11] = new(DirectedStepKind.Fight, 0, ChosenAssault, 6),
            [12] = new(DirectedStepKind.Timed, 0, [], 0, 3),
            [13] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [14] = new(DirectedStepKind.Reach, 727, [], 0),
            [15] = new(DirectedStepKind.Timed, 0, [], 0, 3),
            [16] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [17] = new(DirectedStepKind.Timed, 0, [], 0, 10),
        },

        // M05 No Exit (zone 1117, BUG-0112, APPROXIMATION): only the rendezvous keeps a waypoint (738). The dropship
        // defence alternates "Destroy Ogrix's Armor" (heavy Chosen 543 pairs) and "Defend the Dropship" waves there.
        [751] = new()
        {
            [2] = new(DirectedStepKind.Reach, 738, [], 0),
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [4] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [5] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [6] = new(DirectedStepKind.Fight, 738, [543], 2),
            [7] = new(DirectedStepKind.Fight, 738, ChosenAssault, 4),
            [8] = new(DirectedStepKind.Fight, 738, [543], 2),
            [9] = new(DirectedStepKind.Fight, 738, ChosenAssault, 4),
            [10] = new(DirectedStepKind.Fight, 738, [543], 2),
            [11] = new(DirectedStepKind.Fight, 738, ChosenAssault, 5),
            [12] = new(DirectedStepKind.Fight, 738, [543], 3),
            [13] = new(DirectedStepKind.Fight, 738, ChosenAssault, 6),
        },

        // M07 Trespass / WARCOM infiltration (zone 1101, BUG-0114, APPROXIMATION): no waypoint and no stealth script
        // survive. Security/gadget/forcefield/EMP rows are timed, "Find a Way to Distract the Guards" is a guard fight.
        [810] = new()
        {
            [2] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [4] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [5] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [6] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [7] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [8] = new(DirectedStepKind.Fight, 0, ChosenAssault, 3),
            [9] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [10] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [11] = new(DirectedStepKind.Timed, 0, [], 0, 10),
        },

        // 868 "Defend the Accord Thumper" (open world, BUG-0115, APPROXIMATION): no row has a waypoint and the thumper
        // site is unknown, so locate/navigate are short timers and the defence is an Aranha wave around the player.
        [868] = new()
        {
            [0] = new(DirectedStepKind.Timed, 0, [], 0, 3),
            [2] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [3] = new(DirectedStepKind.Fight, 0, [245, 384], 6),
        },

        // M09 Off the Grid (zone 1106, BUG-0117, APPROXIMATION): no waypoint. The substation hold is three Chosen fights;
        // the NPC meetings inside the instance (Ol' Man Bill, Fuller) and the turret row are timed.
        [742] = new()
        {
            [2] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [4] = new(DirectedStepKind.Fight, 0, ChosenAssault, 4),
            [5] = new(DirectedStepKind.Fight, 0, ChosenAssault, 5),
            [6] = new(DirectedStepKind.Fight, 0, ChosenAssault, 6),
            [7] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [8] = new(DirectedStepKind.Timed, 0, [], 0, 5),
        },

        // M13 Faulkner / Omnidyne facility (zone 1154, BUG-0119, APPROXIMATION): no waypoint. Rally/defence setup,
        // turret, terminal and charge rows are timed; the two "Defend the ASM" rows are Chosen fights.
        [861] = new()
        {
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [4] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [5] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [6] = new(DirectedStepKind.Fight, 0, ChosenAssault, 5),
            [7] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [8] = new(DirectedStepKind.Timed, 0, [], 0, 4),
            [9] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [10] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [11] = new(DirectedStepKind.Fight, 0, ChosenAssault, 6),
            [12] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [13] = new(DirectedStepKind.Timed, 0, [], 0, 4),
        },

        // M15 Agrievan's lab (zone 803, BUG-0120, APPROXIMATION): rows 3-18 have no waypoint and no script survives.
        // Search/rubble/rally/escape/river rows are timed, energy-core rows are Chosen fights; row 19 (Defeat
        // Agrievan) stays bound to the real instance boss (DungeonAuthority).
        [862] = new()
        {
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [4] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [5] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [6] = new(DirectedStepKind.Timed, 0, [], 0, 6),
            [7] = new(DirectedStepKind.Fight, 0, ChosenAssault, 3),
            [8] = new(DirectedStepKind.Fight, 0, ChosenAssault, 4),
            [9] = new(DirectedStepKind.Timed, 0, [], 0, 3),
            [10] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [11] = new(DirectedStepKind.Fight, 0, ChosenAssault, 4),
            [12] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [13] = new(DirectedStepKind.Fight, 0, ChosenAssault, 3),
            [14] = new(DirectedStepKind.Timed, 0, [], 0, 4),
            [15] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [16] = new(DirectedStepKind.Fight, 0, ChosenAssault, 5),
            [17] = new(DirectedStepKind.Timed, 0, [], 0, 3),
            [18] = new(DirectedStepKind.Timed, 0, [], 0, 10),
        },

        [836] = new()
        {
            [2] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [3] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [4] = new(DirectedStepKind.Fight, 0, ChosenAssault, 5),
            [5] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [6] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [7] = new(DirectedStepKind.Timed, 0, [], 0, 8),
            [8] = new(DirectedStepKind.Fight, 0, ChosenAssault, 6),
            [9] = new(DirectedStepKind.Timed, 0, [], 0, 20),
            [10] = new(DirectedStepKind.Reach, 0, [], 0, 0, ThumpDumpLift),
            [12] = new(DirectedStepKind.Timed, 0, [], 0, 5),
            [13] = new(DirectedStepKind.Timed, 0, [], 0, 5),
        },
    };

    private readonly ConcurrentDictionary<(ulong Player, uint Mission, uint Order), long> _directedTimers = new();

    private readonly ConcurrentDictionary<(ulong Player, uint Mission, uint Order), HashSet<ulong>> _directedGroups = new();

    internal static DirectedStep GetDirectedStep(uint missionId, uint order) =>
        DirectedDungeons.TryGetValue(missionId, out var steps) && steps.TryGetValue(order, out var step) ? step : null;

    /// <summary>Called whenever a stage becomes current (and on zone arrival) for directed dungeons.</summary>
    internal void OnDirectedStageActivated(INetworkPlayer player, PlayerMissionState state)
    {
        if (player?.CharacterEntity == null || state == null || state.Status != 2)
        {
            return;
        }

        if (MissionToZoneMap.TryGetValue(state.MissionId, out var zoneId))
        {
            if (_shard.ZoneId != zoneId)
            {
                ScheduleInstanceTransport(player, state, zoneId);
                return;
            }
        }
        else
        {
            zoneId = _shard.ZoneId;
        }

        var step = GetDirectedStep(state.MissionId, state.CurrentStageOrder);
        var key = (player.PlayerId, state.MissionId, state.CurrentStageOrder);
        if (step is { Kind: DirectedStepKind.Timed })
        {
            _directedTimers[key] = (long)_shard.CurrentTimeLong + (long)(step.Seconds * 1000);
            return;
        }

        if (step is not { Kind: DirectedStepKind.Fight })
        {
            return;
        }

        if (_directedGroups.ContainsKey(key))
        {
            return;
        }

        var anchor = ResolveAnchor(step, zoneId, player);
        var group = new HashSet<ulong>();
        for (int i = 0; i < step.Count; i++)
        {
            var angle = (float)(i * 2 * Math.PI / step.Count);
            var pos = anchor + new Vector3(MathF.Cos(angle) * 6f, MathF.Sin(angle) * 6f, 1f);
            var level = (byte)Math.Clamp(player.CharacterEntity.CurrentLevel, 1u, 50u);
            var npc = _shard.EntityMan?.SpawnCharacter(step.MonsterIds[i % step.MonsterIds.Length], pos, null, false, level);
            if (npc != null)
            {
                group.Add(npc.EntityId);
            }
        }

        if (group.Count == 0)
        {
            Logger.Warning("Directed dungeon step {MissionId}/{Order}: no enemy could be spawned; completing the step", state.MissionId, state.CurrentStageOrder);
            CompleteCurrentDirectedStage(player, state);
            return;
        }

        _directedGroups[key] = group;
        Logger.Information("Directed dungeon step {MissionId}/{Order}: spawned {Count} enemies at waypoint {Waypoint}", state.MissionId, state.CurrentStageOrder, group.Count, step.AnchorWaypoint);
    }

    /// <summary>Returns true when the dead character belonged to a directed group (kill handled here).</summary>
    internal bool OnDirectedCharacterDied(CharacterEntity victim)
    {
        if (victim == null || _directedGroups.IsEmpty)
        {
            return false;
        }

        foreach (var (key, group) in _directedGroups.ToArray())
        {
            if (!group.Remove(victim.EntityId))
            {
                continue;
            }

            if (group.Count == 0 && _directedGroups.TryRemove(key, out _))
            {
                var player = _shard.Clients.Values.FirstOrDefault(p => p.PlayerId == key.Player);
                if (player != null && _playerMissions.TryGetValue(key.Player, out var missions) &&
                    missions.TryGetValue(key.Mission, out var state) && state.CurrentStageOrder == key.Order)
                {
                    CompleteCurrentDirectedStage(player, state);
                }
            }

            return true;
        }

        return false;
    }

    private void CompleteCurrentDirectedStage(INetworkPlayer player, PlayerMissionState state)
    {
        foreach (var row in state.Objectives.Values.Where(o => o.Status == 1 && o.Order == state.CurrentStageOrder).ToList())
        {
            CompleteObjective(player, state.MissionId, row.ObjectiveIdx);
        }
    }

    /// <summary>Reach steps: consoles, debris and waypoint-less steps complete near their anchor waypoint.</summary>
    internal void CheckDirectedReach(INetworkPlayer player, Vector3 position, PlayerMissionState state)
    {
        var step = GetDirectedStep(state.MissionId, state.CurrentStageOrder);
        if (step is not { Kind: DirectedStepKind.Reach })
        {
            return;
        }

        // Instanced story content must be in its own zone; open-world steps (e.g. NPE 472) use the current zone.
        if (MissionToZoneMap.TryGetValue(state.MissionId, out var zoneId))
        {
            if (_shard.ZoneId != zoneId)
            {
                return;
            }
        }
        else
        {
            zoneId = _shard.ZoneId;
        }

        var anchor = ResolveAnchor(step, zoneId, player);
        float radius = step.AnchorPosition.HasValue ? 40f : 15f;
        if (Vector3.DistanceSquared(new Vector3(position.X, position.Y, 0), new Vector3(anchor.X, anchor.Y, 0)) <= radius * radius && Math.Abs(position.Z - anchor.Z) <= 25f)
        {
            CompleteCurrentDirectedStage(player, state);
        }
    }

    private static Vector3 ResolveAnchor(DirectedStep step, uint zoneId, INetworkPlayer player) =>
        step.AnchorPosition ?? (step.AnchorWaypoint != 0 ? SDBInterface.GetMissionWaypointPosition(step.AnchorWaypoint, zoneId) : player.CharacterEntity.Position);

    /// <summary>Completes due Timed steps (called from Tick).</summary>
    internal void TickDirectedTimers()
    {
        if (_directedTimers.IsEmpty)
        {
            return;
        }

        var now = (long)_shard.CurrentTimeLong;
        foreach (var (key, due) in _directedTimers.ToArray())
        {
            if (now < due || !_directedTimers.TryRemove(key, out _))
            {
                continue;
            }

            var player = _shard.Clients.Values.FirstOrDefault(p => p.PlayerId == key.Player);
            if (player != null && _playerMissions.TryGetValue(key.Player, out var missions) &&
                missions.TryGetValue(key.Mission, out var state) && state.CurrentStageOrder == key.Order && state.Status == 2)
            {
                CompleteCurrentDirectedStage(player, state);
            }
        }
    }

    // PIN RECONSTRUCTION (BUG-0107): story instances without a match queue (815/810 WARCOM, 817, 836, ...)
    // had no player-facing entry: their "Enter Instance"/"Travel to" row only completes on arrival and the
    // retail transport data (TeleportInstanceCommandDef) carries no zone ids. The transport is reconstructed
    // as a short countdown, after which the player is moved into the mission's instance zone.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(ulong PlayerId, uint MissionId), long> _instanceTransports = new();

    private void ScheduleInstanceTransport(INetworkPlayer player, PlayerMissionState state, uint zoneId)
    {
        var row = state.Objectives.Values.FirstOrDefault(r => r.Status == 1 && r.Order == state.CurrentStageOrder);
        if (row == null || !IsInstanceTransportRow(state, row) ||
            global::GameServer.Controllers.Character.BaseController.GetAvailableQueues().Any(q => q.MissionId == state.MissionId) ||
            !global::GameServer.Test.DataUtils.IsPlayableZone(zoneId))
        {
            return;
        }

        if (_instanceTransports.TryAdd((player.PlayerId, state.MissionId), (long)_shard.CurrentTimeLong + InstanceTransportDelayMs))
        {
            player.SendChat($"[A.E.R.O.] Transport to mission instance in {InstanceTransportDelayMs / 1000} seconds.", global::GameServer.Enums.ChatChannel.SinMessenger);
            Logger.Information("Instance transport scheduled for Mission {MissionId} -> zone {ZoneId}", state.MissionId, zoneId);
        }
    }

    internal const int InstanceTransportDelayMs = 10000;

    private void TickInstanceTransports()
    {
        var now = (long)_shard.CurrentTimeLong;
        foreach (var (key, due) in _instanceTransports)
        {
            if (now < due || !_instanceTransports.TryRemove(key, out _))
            {
                continue;
            }

            var player = _shard.Clients.Values.FirstOrDefault(c => c.PlayerId == key.PlayerId);
            if (player is not global::GameServer.NetworkPlayer np || np.CharacterEntity == null ||
                !MissionToZoneMap.TryGetValue(key.MissionId, out var zoneId) ||
                !_playerMissions.TryGetValue(key.PlayerId, out var missions) ||
                !missions.TryGetValue(key.MissionId, out var state) || state.Status != 2)
            {
                continue;
            }

            var row = state.Objectives.Values.FirstOrDefault(r => r.Status == 1 && r.Order == state.CurrentStageOrder);
            if (row == null || !IsInstanceTransportRow(state, row))
            {
                continue;
            }

            Logger.Information("Instance transport: moving player to zone {ZoneId} for Mission {MissionId}", zoneId, key.MissionId);
            global::GameServer.NetworkPlayer.BeginExitZone(np);
            np.EnterZone(global::GameServer.Test.DataUtils.GetZone(zoneId));
        }
    }

    // The entry row itself, or (after a restart outside the instance) any row between a completed entry row and the return row.
    private static bool IsInstanceTransportRow(PlayerMissionState state, ObjectiveProgress row) =>
        IsBoundDungeonEntry(state.MissionId, row) ||
        (!IsBoundDungeonReturn(state.MissionId, row) &&
         !row.Title.TrimStart().StartsWith("Reach Level", StringComparison.OrdinalIgnoreCase) && // 837: grind in the open world
         !row.Description.TrimStart().StartsWith("Explore", StringComparison.OrdinalIgnoreCase) &&
         state.Objectives.Values.Any(r => r.Status == 2 && r.Order < row.Order && IsBoundDungeonEntry(state.MissionId, r)));
}

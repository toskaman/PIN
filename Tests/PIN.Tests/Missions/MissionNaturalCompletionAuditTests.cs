using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Missions;
using GameServer.Systems.CharacterLifecycle;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Missions;

/// <summary>
/// Round 26 (ACT-101): plays every playable SDB mission with the events the game really produces - never calling
/// CompleteObjective/AdvanceObjective - and reports the first row each mission cannot get past naturally.
/// Stimuli: level 50, walking onto every waypoint of the stage (in each zone holding its chunk) and onto every spawned
/// mission NPC, kills of each enemy faction group, every encounter keyword and client UI event the server emits, zone
/// arrivals, and ten minutes of shard time for timers/defend rows/scripted sequences.
/// Writes research/testing/MISSION_NATURAL_AUDIT.csv; fails only if the count of completable missions regresses.
/// </summary>
[Collection("StaticDB")]
public class MissionNaturalCompletionAuditTests
{
    /// <summary>Raise when the audit improves; the test fails if fewer missions complete naturally.</summary>
    private const int MinimumNaturallyCompletable = 211;

    private static readonly string[][] EncounterKeywords =
    [
        ["ares mission", "operation"], ["crashed lgv", "lgv event", "grease monkey"], ["crashed thumper", "salvage a crashed", "thumper that"],
        ["holdout", "jericho"], ["melding tornado", "tornado"], ["operations or missions in a group", "epic missions in a group", "operations in a group"],
        ["ares job", "featured ares job", "ares jobs", "ares assistance"], ["heart candy buffed", "buff x other players"],
        ["ambush", "wandering encounter"], ["aranha infestation"], ["bandit cache"], ["bird ambush"], ["brontodon carcass"], ["brontodon king"], ["campfire"],
        ["captive civilian"], ["crossfire"], ["drop pod"], ["firefight"], ["loot pinata"], ["nian beast"], ["super bugs"], ["wounded tanken"],
    ];

    private static readonly string[] UiEvents =
    [
        "ammo_resupply", "augment", "augment_select", "authorize", "battleframe_station", "calldown", "deployable_calldown", "door_opened",
        "equip_item", "garage", "glider", "glider_pad", "interact", "job_board", "jumpjet", "lgv", "printer", "relay_antenna", "resupply",
        "salvage", "server_core", "shutter_door", "sin_relay", "sin_server_core", "sin_tower", "sin_uplink", "slot_gear", "slot_visual",
        "strifebringer_explosive", "terminal_4", "terminal_8", "terminal_ARC_JOB_BOARD", "terminal_battleframe_station", "terminal_garage",
        "terminal_interact", "terminal_printer", "terminal_sin", "thumper", "thumper_calldown", "vehicle", "world_map",
    ];

    private static readonly uint[] FactionPerGroup = [2, 8, 5, 0]; // Chosen, Bandit, Wildlife, unfactioned

    private readonly ITestOutputHelper _output;

    public MissionNaturalCompletionAuditTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void EveryPlayableMission_IsPlayedWithNaturalEventsOnly()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
        var missions = SDBInterface.GetMissions().Where(m => m.IsAchievement == 0 && SDBInterface.GetMissionObjectives(m.Id).Count > 0)
            .OrderBy(m => m.Id).ToList();
        Assert.True(missions.Count >= 250, $"only {missions.Count} playable missions loaded");

        var csv = new StringBuilder("mission_id,title,result,blocked_order,blocked_title,blocked_description,waypoint,zone_hint\n");
        int completed = 0;
        foreach (var mission in missions)
        {
            var (done, blocked) = Play(mission.Id);
            if (done)
            {
                completed++;
            }

            var name = AuditSdb.Text(mission.LocalizedNameId);
            csv.Append($"{mission.Id},{Q(name)},{(done ? "COMPLETED" : "BLOCKED")},{blocked?.Order},{Q(blocked?.Title)},{Q(blocked?.Description)},{blocked?.WaypointId},");
            csv.Append(MissionService.MissionToZoneMap.TryGetValue(mission.Id, out var z) ? $"instance {z}" : string.Empty).Append('\n');
        }

        var root = FindRepoRoot();
        if (root != null)
        {
            var dir = Path.Combine(root, "research", "testing");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "MISSION_NATURAL_AUDIT.csv"), csv.ToString(), new UTF8Encoding(false));
        }

        _output.WriteLine($"Naturally completed: {completed}/{missions.Count}");
        Assert.True(completed >= MinimumNaturallyCompletable, $"natural completions regressed: {completed} < {MinimumNaturallyCompletable}");
    }

    private static (bool Done, ObjectiveProgress? Blocked) Play(uint missionId)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { PlayerId = 0x9100, CharacterId = 0x9100 };
        var character = new CharacterEntity(shard, player.CharacterId) { CurrentLevel = 50 };
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);
        var service = new MissionService(shard, shard.EventBus);
        shard.Missions = service;
        shard.Clients[(uint)player.PlayerId] = player;

        if (!service.ActivateMission(player, missionId))
        {
            return (false, null);
        }

        var state = service.GetPlayerMission(player.PlayerId, missionId);
        for (int round = 0; round < 80 && state is { Status: 2 }; round++)
        {
            var before = Signature(state);
            Stimulate(shard, service, player, character, state);
            if (state.Status != 2)
            {
                break;
            }

            if (Signature(state) == before)
            {
                return (false, state.Objectives.Values.Where(o => o.Order == state.CurrentStageOrder && o.Status == 1).OrderBy(o => o.ObjectiveIdx).FirstOrDefault());
            }
        }

        return (state?.Status == 3, null);
    }

    private static string Signature(PlayerMissionState state)
        => state.Status + ":" + state.CurrentStageOrder + ":" + string.Join(",", state.Objectives.Values.OrderBy(o => o.ObjectiveIdx).Select(o => $"{o.Status}/{o.CurrentCount}"));

    private static void Stimulate(FakeShard shard, MissionService service, TestPlayer player, CharacterEntity character, PlayerMissionState state)
    {
        service.OnPlayerLevelChanged(player);

        // walk onto every waypoint of the current stage, in every zone that holds its chunk
        // walk on through the mission's waypoints in order (current stage first, then the next ones): a player heads for
        // the next marker, which also closes un-waypointed travel rows ("Drive to the destination")
        var directed = GetDirectedAnchorWaypoint(state.MissionId, state.CurrentStageOrder);
        foreach (var row in state.Objectives.Values.Where(o => o.Status == 1 || o.Order > state.CurrentStageOrder)
                     .Where(o => o.WaypointId > 0 || (o.Order == state.CurrentStageOrder && directed > 0))
                     .OrderBy(o => o.Order).Take(3)
                     .Select(o => new { o.Order, WaypointId = o.WaypointId > 0 ? o.WaypointId : directed }).ToList())
        {
            var zones = SDBInterface.GetWaypointZones(row.WaypointId);
            if (zones.Count == 0)
            {
                zones.Add(MissionService.MissionToZoneMap.TryGetValue(state.MissionId, out var mz) ? mz : 448u);
            }

            foreach (var zone in zones)
            {
                shard.ZoneId = zone;
                var position = SDBInterface.GetMissionWaypointPosition(row.WaypointId, zone);
                character.Position = position;
                service.CheckWaypointProximity(player, position);
            }
        }

        shard.ZoneId = MissionService.MissionToZoneMap.TryGetValue(state.MissionId, out var missionZone) ? missionZone : 448u;
        service.OnPlayerEnteredZone(player, shard.ZoneId);

        // stand in the Copacabana hub (hub-arrival rows), which also spawns the zone's mission NPCs
        var hub = new Vector3(-380f, -428f, 428.5f);
        character.Position = hub;
        player.CurrentZone = new GameServer.Data.Zone { ID = shard.ZoneId };
        service.CheckWaypointProximity(player, hub);

        // meet every mission NPC that is standing in the world
        foreach (var npc in MissionNpcs(service))
        {
            character.Position = npc.Position;
            service.CheckWaypointProximity(player, npc.Position);
        }

        // Round 31: the story NPCs placed at an outpost (Platt, Oilspill, Harrelson...) only appear in the zone they
        // stand in, like on a real shard; visit each such zone, let the NPC spawn, then walk up to it.
        foreach (var zone in GameServer.Systems.Missions.MissionNpcs.All.Select(n => n.ZoneId).Distinct())
        {
            EnsureOutposts(shard, zone);
            shard.ZoneId = zone;
            player.CurrentZone = new GameServer.Data.Zone { ID = zone };
            service.CheckWaypointProximity(player, character.Position);
            foreach (var npc in MissionNpcs(service))
            {
                character.Position = npc.Position;
                service.CheckWaypointProximity(player, npc.Position);
            }
        }

        shard.ZoneId = missionZone;
        player.CurrentZone = new GameServer.Data.Zone { ID = missionZone };

        // kills of every enemy group
        foreach (var faction in FactionPerGroup)
        {
            for (int i = 0; i < 25 && state.Status == 2; i++)
            {
                var victim = new CharacterEntity(shard, 0x7700_0000UL + (ulong)i) { TypeId = 1196, LastAttacker = character };
                if (faction != 0)
                {
                    victim.SetHostilityInfo(new AeroMessages.GSS.HostilityInfoData { Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction, FactionId = (byte)faction });
                }

                shard.EventBus.Publish(new CharacterDiedEvent(victim));
            }
        }

        // statistics through the real producers: crystite income, XP, reputation, a vendor purchase, a revive
        player.Inventory.AddResource(10, 5000);
        character.AddExperience(5000);
        character.AddFactionReputation(1, 500);
        service.OnPlayerStat(player, MissionStat.Purchase);
        service.OnPlayerStat(player, MissionStat.EmoteAudience, 10);         // BaseController.PerformEmote
        service.OnPlayerStat(player, MissionStat.GroupVehicleDistance, 100000); // MovementRelay.VehicleMovementInput
        var ally = new CharacterEntity(shard, 0x9200);
        ally.SetControllingPlayer(new TestPlayer(shard) { PlayerId = 0x9200, CharacterId = 0x9200 });
        for (int i = 0; i < 10; i++)
        {
            shard.EventBus.Publish(new CharacterRevivedEvent(ally, character));
        }

        foreach (var keywords in EncounterKeywords)
        {
            service.OnEncounterCompleted(player, keywords);
        }

        foreach (var uiEvent in UiEvents)
        {
            service.HandleClientUIEvent(player, uiEvent);
        }

        // ten minutes of shard time (timed rows, defend rows, scripted sequences, instance transports)
        for (int t = 0; t < 600 && state.Status == 2; t++)
        {
            shard.CurrentTimeLong += 1000;
            service.Tick(1.0, shard.CurrentTimeLong, default);
        }
    }

    private static void EnsureOutposts(FakeShard shard, uint zone)
    {
        if (shard.Outposts.ContainsKey(zone))
        {
            return;
        }

        foreach (var entry in GameServer.StaticDB.CustomDBInterface.GetZoneOutposts(zone))
        {
            shard.EntityMan.SpawnOutpost(entry.Value);
        }
    }

    private static uint GetDirectedAnchorWaypoint(uint missionId, uint stage)
    {
        var field = typeof(MissionService).GetField("DirectedDungeons", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (field?.GetValue(null) is not System.Collections.IDictionary all || !all.Contains(missionId) || all[missionId] is not System.Collections.IDictionary steps || !steps.Contains(stage))
        {
            return 0;
        }

        var step = steps[stage]!;
        return step.GetType().GetProperty("AnchorWaypoint")?.GetValue(step) is uint w ? w : 0;
    }

    private static IEnumerable<CharacterEntity> MissionNpcs(MissionService service)
    {
        var field = typeof(MissionService).GetField("_missionNpcs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return field?.GetValue(service) is System.Collections.Concurrent.ConcurrentDictionary<uint, CharacterEntity> npcs
            ? npcs.Values.Where(n => n != null).ToList()
            : [];
    }

    private static string Q(string? s) => "\"" + (s ?? string.Empty).Replace("\"", "'").Replace("\n", " ").Replace("\r", " ") + "\"";

    private static string? FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
            {
                return dir.FullName;
            }
        }

        return null;
    }
}

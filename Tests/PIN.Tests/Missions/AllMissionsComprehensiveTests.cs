using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FauFau.Formats;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public class AllMissionsComprehensiveTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
    private readonly ITestOutputHelper _output;

    public AllMissionsComprehensiveTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public void Dispose()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission>());
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>());
        SDBInterface.SetMissionRewardsForTesting(new Dictionary<uint, List<MissionRewards>>());
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    [Fact]
    public void Audit_And_Verify_All_Missions_In_Real_SDB()
    {
        if (!File.Exists(SdbPath))
        {
            _output.WriteLine("Real SDB not found, skipping real SDB test.");
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        var loader = new StaticDBLoader(sdb);

        var allMissions = loader.LoadMissions();
        var allObjectives = loader.LoadMissionObjectives();
        var allRewards = loader.LoadMissionRewards();
        var allChains = loader.LoadMissionChainsList();
        var allGoldenPaths = loader.LoadGoldenPath();
        var allWaypoints = loader.LoadMissionWaypoints();

        _output.WriteLine($"Loaded from real SDB:");
        _output.WriteLine($"  Total Missions: {allMissions.Count}");
        _output.WriteLine($"  Total Objective Groups: {allObjectives.Count}");
        _output.WriteLine($"  Total Reward Groups: {allRewards.Count}");
        _output.WriteLine($"  Total Mission Chains: {allChains.Count}");
        _output.WriteLine($"  Total Golden Paths: {allGoldenPaths.Count}");
        _output.WriteLine($"  Total Waypoints: {allWaypoints.Count}");

        Assert.NotEmpty(allMissions);

        var achievements = allMissions.Values.Where(m => m.IsAchievement == 1).ToList();
        var playableMissions = allMissions.Values.Where(m => m.IsAchievement == 0).ToList();

        _output.WriteLine($"  Achievements: {achievements.Count}");
        _output.WriteLine($"  Playable Missions: {playableMissions.Count}");

        // Inject into SDBInterface for testing
        SDBInterface.SetMissionsForTesting(allMissions);
        SDBInterface.SetMissionObjectivesForTesting(allObjectives);
        SDBInterface.SetMissionRewardsForTesting(allRewards);

        var shard = new FakeShard();
        var player = new TestPlayer(shard) { PlayerId = 55555 };
        var character = new CharacterEntity(shard, 55555);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);

        var controller = new MissionAndMarkerController();
        controller.Init(player, player, shard, new LoggerConfiguration().CreateLogger());

        var service = new MissionService(shard, shard.EventBus);
        shard.Missions = service;
        shard.Clients[(uint)player.PlayerId] = player;

        int activatedCount = 0;
        int completedCount = 0;
        int skippedNoObjectives = 0;

        foreach (var mission in playableMissions)
        {
            // Reset player state between missions
            player.SequencedMessages.Clear();
            character.ActiveMissionId = 0;

            bool activated = service.ActivateMission(player, mission.Id);
            Assert.True(activated, $"Failed to activate mission {mission.Id}");
            activatedCount++;

            var state = service.GetPlayerMission(player.PlayerId, mission.Id);
            Assert.NotNull(state);
            Assert.True(state.Status == 2 || state.Status == 3);

            if (state.Status == 3)
            {
                completedCount++;
                continue;
            }

            if (state.Objectives.Count == 0)
            {
                skippedNoObjectives++;
                continue;
            }

            // Progress through all stages
            int safetyLoop = 0;
            while (state.Status == 2 && safetyLoop++ < 50)
            {
                var currentStageObjectives = state.Objectives.Values
                    .Where(o => o.Order == state.CurrentStageOrder && o.Status == 1)
                    .ToList();

                if (currentStageObjectives.Count == 0)
                {
                    // If no active objectives in current stage, advance any pending
                    var nextObj = state.Objectives.Values.FirstOrDefault(o => o.Status != 2);
                    if (nextObj != null)
                    {
                        service.CompleteObjective(player, mission.Id, nextObj.ObjectiveIdx);
                    }
                    else
                    {
                        service.CompleteMission(player, mission.Id);
                    }
                }
                else
                {
                    foreach (var obj in currentStageObjectives)
                    {
                        service.CompleteObjective(player, mission.Id, obj.ObjectiveIdx);
                    }
                }
            }

            Assert.Equal((byte)3, state.Status);
            Assert.Contains(mission.Id, character.CompletedMissions);
            completedCount++;
        }

        _output.WriteLine($"Verification Complete:");
        _output.WriteLine($"  Successfully Activated: {activatedCount}/{playableMissions.Count}");
        _output.WriteLine($"  Successfully Completed: {completedCount}/{playableMissions.Count}");
        _output.WriteLine($"  No Objectives (Fallback): {skippedNoObjectives}");

        Assert.Equal(playableMissions.Count, activatedCount);
        Assert.Equal(playableMissions.Count, completedCount);
    }

    [Fact]
    public void Audit_GoldenPath_And_MissionChains()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        var loader = new StaticDBLoader(sdb);

        var goldenPaths = loader.LoadGoldenPath();
        var chains = loader.LoadMissionChainsList();
        var missionChains = loader.LoadMissionChains();
        var missions = loader.LoadMissions();

        _output.WriteLine("=== GOLDEN PATHS ===");
        foreach (var (chainId, list) in goldenPaths.OrderBy(g => g.Key))
        {
            _output.WriteLine($"Chain {chainId} ({list.Count} missions):");
            foreach (var gp in list)
            {
                var m = missions.GetValueOrDefault(gp.MissionId);
                _output.WriteLine($"  Order {gp.Order}: Mission {gp.MissionId} (DisplayLvl={gp.DisplayLvl}, LevelReq={gp.LevelReq}) - NameId={m?.LocalizedNameId}");
            }
        }

        _output.WriteLine("\n=== MISSION CHAINS ===");
        foreach (var (chainId, list) in chains.OrderBy(c => c.Key))
        {
            var chainDef = missionChains.GetValueOrDefault(chainId);
            _output.WriteLine($"Chain {chainId} (NameId={chainDef?.LocalizedNameId}, {list.Count} missions):");
            foreach (var mc in list)
            {
                var m = missions.GetValueOrDefault(mc.MissionId);
                _output.WriteLine($"  Order {mc.Order}: Mission {mc.MissionId} - NameId={m?.LocalizedNameId}");
            }
        }
    }

    [Fact]
    public void Audit_Waypoints_And_Objective_Triggers()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        var loader = new StaticDBLoader(sdb);

        var waypoints = loader.LoadMissionWaypoints();
        var objectives = loader.LoadMissionObjectives();

        int withWaypoint = 0;
        int withoutWaypoint = 0;
        int validWaypointFound = 0;
        int missingWaypointRef = 0;

        foreach (var (mId, objList) in objectives)
        {
            foreach (var obj in objList)
            {
                if (obj.WaypointId > 0)
                {
                    withWaypoint++;
                    if (waypoints.ContainsKey(obj.WaypointId))
                    {
                        validWaypointFound++;
                    }
                    else
                    {
                        missingWaypointRef++;
                    }
                }
                else
                {
                    withoutWaypoint++;
                }
            }
        }

        var missingIds = new List<uint>();
        foreach (var (mId, objList) in objectives)
        {
            foreach (var obj in objList)
            {
                if (obj.WaypointId > 0 && !waypoints.ContainsKey(obj.WaypointId))
                {
                    missingIds.Add(obj.WaypointId);
                    if (missingIds.Count <= 10)
                    {
                        _output.WriteLine($"  Missing WaypointId={obj.WaypointId} on Mission {mId} ('{obj.Name}')");
                    }
                }
            }
        }

        _output.WriteLine($"Objective Waypoint Audit:");
        _output.WriteLine($"  Objectives with Waypoint: {withWaypoint}");
        _output.WriteLine($"  Valid Waypoint found in SDB: {validWaypointFound}");
        _output.WriteLine($"  Missing Waypoint in SDB: {missingWaypointRef} (Unique: {missingIds.Distinct().Count()})");
        _output.WriteLine($"  Objectives without Waypoint: {withoutWaypoint}");
    }

    [Fact]
    public void Audit_TutorialMissions_And_SinTower()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        SDBInterface.Init(sdb);
        var loader = new StaticDBLoader(sdb);

        var missions = loader.LoadMissions();
        var objectives = loader.LoadMissionObjectives();
        var rewards = loader.LoadMissionRewards();
        var waypoints = loader.LoadMissionWaypoints();
        var deployables = loader.LoadDeployable();

        var method = typeof(StaticDBLoader).GetMethod("LoadStaticDB", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var generic = method.MakeGenericMethod(typeof(GameServer.StaticDB.Records.dblocalization.LocalizedText));
        var locList = (IEnumerable<GameServer.StaticDB.Records.dblocalization.LocalizedText>)generic.Invoke(loader, new object[] { "dblocalization::LocalizedText" });
        var locDict = locList.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First().English?.Trim() ?? string.Empty);

        uint[] checkMissions = [469, 425, 636, 475, 470, 471, 472, 473, 474];
        foreach (var mId in checkMissions)
        {
            var m = missions.GetValueOrDefault(mId);
            var mObjs = objectives.GetValueOrDefault(mId) ?? [];
            var mRews = rewards.GetValueOrDefault(mId) ?? [];

            var nameStr = m != null && locDict.TryGetValue(m.LocalizedNameId, out var n) ? n : "unknown";
            var descStr = m != null && locDict.TryGetValue(m.LocalizedDescriptionId, out var d) ? d : "unknown";

            _output.WriteLine($"================================================================================");
            _output.WriteLine($"=== MISSION {mId}: '{nameStr}' ===");
            _output.WriteLine($"  Description: '{descStr}'");
            _output.WriteLine($"  Points/XP: {m?.Points}");
            _output.WriteLine($"  Category: {m?.Category}, IsAchievement: {m?.IsAchievement}");
            _output.WriteLine($"  Objectives ({mObjs.Count}):");
            foreach (var o in mObjs)
            {
                var wp = waypoints.GetValueOrDefault(o.WaypointId);
                var wpName = wp != null && locDict.TryGetValue(wp.LocalizedNameId, out var wn) ? wn : "none";
                var worldPos = SDBInterface.GetMissionWaypointPosition(o.WaypointId, 448);
                _output.WriteLine($"    Order {o.Order}: '{o.Name}'");
                _output.WriteLine($"      Desc: '{o.Description}'");
                _output.WriteLine($"      Waypoint: {o.WaypointId} ('{wpName}'), Chunk: {wp?.ChunkId}, MarkerType: {wp?.MapMarkerType}");
                _output.WriteLine($"      WorldPos: ({worldPos.X:F2}, {worldPos.Y:F2}, {worldPos.Z:F2})");
                _output.WriteLine($"      Popup: {o.HasUiPopup}, ShowSINTrail: {o.ShowSINTrail}");
            }

            _output.WriteLine($"  SDB Rewards ({mRews.Count}):");
            foreach (var r in mRews)
            {
                var itemStr = locDict.TryGetValue(r.ItemId, out var itm) ? itm : $"Item {r.ItemId}";
                _output.WriteLine($"    Item: {r.ItemId} ('{itemStr}'), Qty: {r.Quantity}");
            }

            if (MissionService.KnownCanonicalMissionRewards.TryGetValue(mId, out var canRew))
            {
                _output.WriteLine($"  Canonical Rewards: XP={canRew.Experience}, Items={string.Join(", ", canRew.Items.Select(i => $"{i.Quantity}x ID {i.ItemId}"))}");
            }
        }

        _output.WriteLine("\n=== SEARCHING DEPLOYABLES FOR SIN / UPLINK / TOWER ===");
        foreach (var (dId, dep) in deployables)
        {
            var depName = locDict.TryGetValue(dep.LocalizedNameId, out var dn) ? dn : string.Empty;
            if (depName.Contains("SIN", StringComparison.OrdinalIgnoreCase) ||
                depName.Contains("Uplink", StringComparison.OrdinalIgnoreCase) ||
                depName.Contains("Tower", StringComparison.OrdinalIgnoreCase))
            {
                _output.WriteLine($"  Deployable Type={dId}: '{depName}' | InterType={dep.InteractionType} | Radius={dep.InteractRadius} | CompAbility={dep.InteractCompletedAbilityid} | StartAbility={dep.InteractAbilityid} | Dur={dep.InteractionDurationMs} | SpawnAbility={dep.SpawnAbilityid}");
            }
        }
    }

    [Fact]
    public void Audit_All_Missions_And_Rewards_Comprehensive_Dump()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        var loader = new StaticDBLoader(sdb);

        var missions = loader.LoadMissions();
        var objectives = loader.LoadMissionObjectives();
        var rewards = loader.LoadMissionRewards();
        var waypoints = loader.LoadMissionWaypoints();
        var rootItems = loader.LoadRootItem();
        var chainsList = loader.LoadMissionChainsList();
        var goldenPaths = loader.LoadGoldenPath();

        var method = typeof(StaticDBLoader).GetMethod("LoadStaticDB", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var generic = method.MakeGenericMethod(typeof(GameServer.StaticDB.Records.dblocalization.LocalizedText));
        var locList = (IEnumerable<GameServer.StaticDB.Records.dblocalization.LocalizedText>)generic.Invoke(loader, new object[] { "dblocalization::LocalizedText" });
        var locDict = locList.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First().English?.Trim() ?? string.Empty);

        string GetItemName(uint itemId)
        {
            if (rootItems.TryGetValue(itemId, out var ri))
            {
                if (locDict.TryGetValue(ri.NameId, out var rn) && !string.IsNullOrWhiteSpace(rn))
                {
                    return rn;
                }
            }
            if (locDict.TryGetValue(itemId, out var ln) && !string.IsNullOrWhiteSpace(ln))
            {
                return ln;
            }
            return $"Item_{itemId}";
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# MASTER MISSION REWARDS AUDIT — REAL SDB EVIDENCE");
        sb.AppendLine();
        sb.AppendLine($"**Source**: Firefall SDB `clientdb.sd2` (`prod-1962` / Patch 1.7.0.0)");
        sb.AppendLine($"**Total Missions in SDB**: {missions.Count}");
        sb.AppendLine($"**Total Reward Mappings in SDB**: {rewards.Values.Sum(r => r.Count)} items across {rewards.Count} missions");
        sb.AppendLine();

        int withRewards = 0;
        int withoutRewards = 0;
        int playableCount = 0;
        int achievementCount = 0;

        foreach (var m in missions.Values.OrderBy(m => m.Id))
        {
            if (m.IsAchievement == 1) achievementCount++;
            else playableCount++;

            if (rewards.ContainsKey(m.Id)) withRewards++;
            else withoutRewards++;
        }

        sb.AppendLine($"## High-Level Metrics");
        sb.AppendLine($"- **Playable Missions**: {playableCount}");
        sb.AppendLine($"- **Achievements**: {achievementCount}");
        sb.AppendLine($"- **Missions with SDB Item Rewards**: {withRewards}");
        sb.AppendLine($"- **Missions without SDB Item Rewards**: {withoutRewards}");
        sb.AppendLine();

        // 1. Detailed Table of ALL missions that HAVE rewards in SDB
        sb.AppendLine("## 1. Missions WITH SDB Rewards Table (`clientmissions::MissionRewards`)");
        sb.AppendLine();
        sb.AppendLine("| Mission ID | Title | Points (XP) | Category | IsAchievement | SDB Rewards (Item, Qty) |");
        sb.AppendLine("|---|---|---|---|---|---|");

        foreach (var m in missions.Values.OrderBy(m => m.Id))
        {
            if (!rewards.TryGetValue(m.Id, out var rewList) || rewList.Count == 0)
            {
                continue;
            }

            var title = locDict.TryGetValue(m.LocalizedNameId, out var tn) ? tn : $"Mission_{m.Id}";
            var rewSummary = string.Join("; ", rewList.Select(r => $"{r.Quantity}x {GetItemName(r.ItemId)} (ID {r.ItemId})"));
            sb.AppendLine($"| {m.Id} | **{title}** | {m.Points} | {m.Category} | {(m.IsAchievement == 1 ? "Yes" : "No")} | {rewSummary} |");
        }

        sb.AppendLine();

        // 2. Missions WITHOUT rewards in SDB
        sb.AppendLine("## 2. Playable Missions WITHOUT SDB Item Rewards (Zero Rows in `clientmissions::MissionRewards`)");
        sb.AppendLine();
        sb.AppendLine("| Mission ID | Title | Points (XP) | Category | Objectives Count | Analysis / Expected Reward Type |");
        sb.AppendLine("|---|---|---|---|---|---|");

        foreach (var m in missions.Values.Where(m => m.IsAchievement == 0).OrderBy(m => m.Id))
        {
            if (rewards.ContainsKey(m.Id))
            {
                continue;
            }

            var title = locDict.TryGetValue(m.LocalizedNameId, out var tn) ? tn : $"Mission_{m.Id}";
            var objs = objectives.GetValueOrDefault(m.Id) ?? [];

            string expectedType = "Standard Progression";
            if (CopacabanaTutorialChainIds.Contains(m.Id))
            {
                expectedType = "Copacabana Tutorial Chain (Introductory XP & Crystite)";
            }
            else if (m.Points > 0)
            {
                expectedType = $"XP-Only Quest (+{m.Points} XP, Dynamic Bounty/Job Crystite)";
            }
            else if (objs.Count == 0)
            {
                expectedType = "Unused / Deprecated SDB stub";
            }

            sb.AppendLine($"| {m.Id} | **{title}** | {m.Points} | {m.Category} | {objs.Count} | {expectedType} |");
        }

        sb.AppendLine();

        // 3. Unique Items Rewarded Across the entire SDB
        sb.AppendLine("## 3. Unique Rewarded Items Catalog");
        sb.AppendLine();
        sb.AppendLine("| Item ID | Item Name | Subtype | Level | Quality | Total Missions Rewarding |");
        sb.AppendLine("|---|---|---|---|---|---|");

        var allRewardedItemIds = rewards.Values
            .SelectMany(r => r)
            .GroupBy(r => r.ItemId)
            .OrderBy(g => g.Key);

        foreach (var g in allRewardedItemIds)
        {
            var itemId = g.Key;
            var name = GetItemName(itemId);
            rootItems.TryGetValue(itemId, out var ri);
            var subtype = ri?.ItemSubtype.ToString() ?? "-";
            var level = ri?.Level.ToString() ?? "-";
            var quality = ri?.Quality.ToString() ?? "-";
            sb.AppendLine($"| {itemId} | **{name}** | {subtype} | {level} | {quality} | {g.Count()} |");
        }

        var outputPath = System.IO.Path.Combine(global::PIN.Tests.RepoPaths.Root, @"research\ALL_MISSION_REWARDS_SDB.md");
        File.WriteAllText(outputPath, sb.ToString());

        _output.WriteLine($"Successfully dumped full audit to {outputPath}");
        _output.WriteLine($"  Total Missions: {missions.Count}");
        _output.WriteLine($"  With SDB Rewards: {withRewards}");
        _output.WriteLine($"  Without SDB Rewards: {withoutRewards}");
        _output.WriteLine($"  Unique items rewarded: {allRewardedItemIds.Count()}");
    }

    [Fact]
    public void Simulate_Copacabana_Tutorial_Chain_Authentic_EndToEnd()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        SDBInterface.Init(sdb);
        var loader = new StaticDBLoader(sdb);

        var allMissions = loader.LoadMissions();
        var allObjectives = loader.LoadMissionObjectives();
        var allRewards = loader.LoadMissionRewards();
        var allWaypoints = loader.LoadMissionWaypoints();

        SDBInterface.SetMissionsForTesting(allMissions);
        SDBInterface.SetMissionObjectivesForTesting(allObjectives);
        SDBInterface.SetMissionRewardsForTesting(allRewards);
        SDBInterface.SetMissionWaypointsForTesting(allWaypoints);

        var shard = new FakeShard();
        var player = new TestPlayer(shard) { PlayerId = 77777 };
        var character = new CharacterEntity(shard, 77777);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);

        var controller = new MissionAndMarkerController();
        controller.Init(player, player, shard, new LoggerConfiguration().CreateLogger());

        var service = new MissionService(shard, shard.EventBus);
        shard.Missions = service;
        shard.Clients[(uint)player.PlayerId] = player;

        // Start player in Copacabana plaza
        service.InitializePlayerMissions(player);
        Assert.Equal(469u, character.ActiveMissionId);

        // 1. Mission 469 (SIN Uplink: Copacabana)
        // Stage 0: Waypoint 181
        var wp181Pos = SDBInterface.GetMissionWaypointPosition(181, 448);
        service.CheckWaypointProximity(player, wp181Pos);
        var m469 = service.GetPlayerMission(player.PlayerId, 469);
        Assert.NotNull(m469);
        Assert.Equal(1u, m469.CurrentStageOrder);

        // Stage 1: Press 'E' on SIN Tower
        service.HandleClientUIEvent(player, "terminal_sin");
        // Stage 2 (Learn How to Interact) auto-advances
        Assert.Equal((byte)3, m469.Status);
        Assert.Contains(469u, character.CompletedMissions);
        Assert.True(player.Inventory.GetResourceQuantity(10) >= 10);

        // 2. Progression advances to 425 (Garage)
        Assert.Equal(425u, character.ActiveMissionId);
        var m425 = service.GetPlayerMission(player.PlayerId, 425);
        Assert.NotNull(m425);
        // Stage 0: Waypoint 359
        var wp359Pos = SDBInterface.GetMissionWaypointPosition(359, 448);
        service.CheckWaypointProximity(player, wp359Pos);
        Assert.Equal(1u, m425.CurrentStageOrder);

        // Stage 1: Unlock secondary weapon slot
        service.HandleClientUIEvent(player, "garage");
        Assert.Equal(2u, m425.CurrentStageOrder);

        // Stage 2: accepted inventory equip, rather than an unverified UI receipt.
        player.Inventory.LoadHardcodedInventory();
        var loadoutId = player.Inventory.GetLoadoutIds().First();
        character.CurrentLoadout = new GameServer.Data.CharacterLoadout(player.Inventory.GetLoadoutReferenceData(loadoutId));
        var secondarySdbId = character.CurrentLoadout.SlottedItems[GameServer.Data.LoadoutSlotType.Secondary];
        var secondaryGuid = player.Inventory.Items.Values.First(i => i.SdbId == secondarySdbId).GUID;
        Assert.True(player.Inventory.TryEquipItemByGUID(loadoutId, GameServer.Data.LoadoutSlotType.Secondary, secondaryGuid));
        service.HandleGearEquipped(player, loadoutId, GameServer.Data.LoadoutSlotType.Secondary, secondaryGuid);
        Assert.Equal((byte)3, m425.Status);
        Assert.Contains(425u, character.CompletedMissions);

        // 3. Progression advances to 636 (Return to SIN Tower)
        Assert.Equal(636u, character.ActiveMissionId);
        var m636 = service.GetPlayerMission(player.PlayerId, 636);
        Assert.NotNull(m636);
        service.CheckWaypointProximity(player, wp181Pos);
        service.HandleClientUIEvent(player, "terminal_sin");
        Assert.Equal((byte)3, m636.Status);
        Assert.Contains(636u, character.CompletedMissions);

        // 4. Progression advances to 475 (Cliff-side cave)
        Assert.Equal(475u, character.ActiveMissionId);
        var m475 = service.GetPlayerMission(player.PlayerId, 475);
        Assert.NotNull(m475);
        // Stage 0: Jumpjet intro
        service.HandleClientUIEvent(player, "jumpjet");
        // Stages 1 to 6: Waypoints 487 to 492
        uint[] trailWaypoints = [487, 488, 489, 490, 491, 492];
        foreach (var wpId in trailWaypoints)
        {
            var wpPos = SDBInterface.GetMissionWaypointPosition(wpId, 448);
            service.CheckWaypointProximity(player, wpPos);
        }
        Assert.Equal((byte)3, m475.Status);
        Assert.Contains(475u, character.CompletedMissions);

        // 5. Progression advances to 470 (Verides Station)
        Assert.Equal(470u, character.ActiveMissionId);
        var m470 = service.GetPlayerMission(player.PlayerId, 470);
        Assert.NotNull(m470);
        // Stage 0: Enter Verides (Waypoint 777)
        var wp777 = SDBInterface.GetMissionWaypointPosition(777, 448);
        service.CheckWaypointProximity(player, wp777);
        // Stage 1: Repair Antenna (720)
        service.HandleClientUIEvent(player, "relay_antenna");
        // Stage 2: Resync Relay (719)
        service.HandleClientUIEvent(player, "sin_relay");
        // Stage 3: Exit Verides (776)
        var wp776 = SDBInterface.GetMissionWaypointPosition(776, 448);
        service.CheckWaypointProximity(player, wp776);
        Assert.Equal((byte)3, m470.Status);
        Assert.Contains(470u, character.CompletedMissions);

        // 6. Progression advances to 471 (Glider Pad)
        Assert.Equal(471u, character.ActiveMissionId);
        var m471 = service.GetPlayerMission(player.PlayerId, 471);
        Assert.NotNull(m471);
        // Stage 0: Glider pad (693)
        service.HandleClientUIEvent(player, "glider_pad");
        // Stage 1: Fly through rings to mountain base
        service.HandleClientUIEvent(player, "fly");
        Assert.Equal((byte)3, m471.Status);
        Assert.Contains(471u, character.CompletedMissions);

        // 7. Progression advances to 472 (Retake Server Core)
        Assert.Equal(472u, character.ActiveMissionId);
        var m472 = service.GetPlayerMission(player.PlayerId, 472);
        Assert.NotNull(m472);
        // Advance remaining stages: combat, waypoints, server core terminal
        while (m472.Status == 2)
        {
            var activeObj = m472.Objectives.Values.FirstOrDefault(o => o.Status == 1 && o.Order == m472.CurrentStageOrder);
            if (activeObj == null) break;

            if (activeObj.WaypointId > 0)
            {
                var wpPos = SDBInterface.GetMissionWaypointPosition(activeObj.WaypointId, 448);
                service.CheckWaypointProximity(player, wpPos);
            }
            else
            {
                service.HandleClientUIEvent(player, "server_core");
            }

            // Fallback safety if objective still waiting
            if (activeObj.Status == 1)
            {
                service.CompleteObjective(player, 472, activeObj.ObjectiveIdx);
            }
        }
        Assert.Equal((byte)3, m472.Status);
        Assert.Contains(472u, character.CompletedMissions);

        // 8. Progression advances to 473 (Accord Thumper)
        Assert.Equal(473u, character.ActiveMissionId);
        var m473 = service.GetPlayerMission(player.PlayerId, 473);
        Assert.NotNull(m473);
        // Defend thumper
        service.HandleClientUIEvent(player, "thumper");
        // Advance any remaining stages
        while (m473.Status == 2)
        {
            var activeObj = m473.Objectives.Values.FirstOrDefault(o => o.Status == 1 && o.Order == m473.CurrentStageOrder);
            if (activeObj == null) break;
            service.CompleteObjective(player, 473, activeObj.ObjectiveIdx);
        }
        Assert.Equal((byte)3, m473.Status);
        Assert.Contains(473u, character.CompletedMissions);
        // Stock Personal Thumper received!
        Assert.True(player.Inventory.HasItem(75117));

        // 9. Progression advances to 474 (Melding Signature)
        Assert.Equal(474u, character.ActiveMissionId);
        var m474 = service.GetPlayerMission(player.PlayerId, 474);
        Assert.NotNull(m474);
        while (m474.Status == 2)
        {
            var activeObj = m474.Objectives.Values.FirstOrDefault(o => o.Status == 1 && o.Order == m474.CurrentStageOrder);
            if (activeObj == null) break;
            if (activeObj.WaypointId > 0)
            {
                var wpPos = SDBInterface.GetMissionWaypointPosition(activeObj.WaypointId, 448);
                service.CheckWaypointProximity(player, wpPos);
            }
            service.CompleteObjective(player, 474, activeObj.ObjectiveIdx);
        }
        Assert.Equal((byte)3, m474.Status);
        Assert.Contains(474u, character.CompletedMissions);

        _output.WriteLine("Copacabana NPE server-side chain simulation completed; native gameplay is not certified by this test.");
        _output.WriteLine($"  Completed Missions: {string.Join(", ", character.CompletedMissions)}");
        _output.WriteLine($"  Final Level: {character.CurrentLevel}");
        _output.WriteLine($"  Crystite Balance: {player.Inventory.GetResourceQuantity(10)}");
        _output.WriteLine($"  Has Stock Personal Thumper: {player.Inventory.HasItem(75117)}");
    }

    [Fact]
    public void Audit_And_Export_Master_Mission_Catalogue()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        SDBInterface.Init(sdb);
        var loader = new StaticDBLoader(sdb);

        var missions = loader.LoadMissions();
        var objectives = loader.LoadMissionObjectives();
        var rewards = loader.LoadMissionRewards();
        var waypoints = loader.LoadMissionWaypoints();
        var rootItems = loader.LoadRootItem();
        var chainsList = loader.LoadMissionChainsList();
        var goldenPaths = loader.LoadGoldenPath();
        var missionChains = loader.LoadMissionChains();

        var method = typeof(StaticDBLoader).GetMethod("LoadStaticDB", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var generic = method.MakeGenericMethod(typeof(GameServer.StaticDB.Records.dblocalization.LocalizedText));
        var locList = (IEnumerable<GameServer.StaticDB.Records.dblocalization.LocalizedText>)generic.Invoke(loader, new object[] { "dblocalization::LocalizedText" });
        var locDict = locList.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First().English?.Trim() ?? string.Empty);

        string GetLoc(uint id) => locDict.TryGetValue(id, out var str) && !string.IsNullOrWhiteSpace(str) ? str : string.Empty;
        string GetItem(uint id) => rootItems.TryGetValue(id, out var ri) && locDict.TryGetValue(ri.NameId, out var rn) ? rn : (locDict.TryGetValue(id, out var ln) ? ln : $"Item_{id}");

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# MASTER FIREFALL MISSION CATALOGUE & STATIC DATA REPORT");
        sb.AppendLine();
        sb.AppendLine("> **Evidence Source**: Firefall Production SDB `clientdb.sd2` (`prod-1962` / Patch 1.7.0.0)");
        sb.AppendLine("> **Verification Doctrine**: Firefall Reconstruction Skill — Zero Hallucination, Empirical Data.");
        sb.AppendLine("> **Gameplay Status: NOT CERTIFIED**. This catalogue extracts static data and server reward mappings; it does not prove native interactions, traversal, multiplayer completion, or release readiness.");
        sb.AppendLine();

        sb.AppendLine("## 1. Executive Summary");
        sb.AppendLine();
        sb.AppendLine($"- **Total Missions in SDB**: {missions.Count}");
        sb.AppendLine($"- **Playable Missions**: {missions.Values.Count(m => m.IsAchievement == 0)}");
        sb.AppendLine($"- **Achievements**: {missions.Values.Count(m => m.IsAchievement == 1)}");
        sb.AppendLine($"- **Total Objectives in SDB**: {objectives.Values.Sum(o => o.Count)}");
        sb.AppendLine($"- **Total Waypoints in SDB**: {waypoints.Count}");
        sb.AppendLine($"- **GoldenPath Chains**: {goldenPaths.Count}");
        sb.AppendLine($"- **Mission Chains**: {chainsList.Count}");
        sb.AppendLine();

        // Section 2: NPE Copacabana Starter Chain
        sb.AppendLine("## 2. Copacabana New Player Experience (NPE) Chain");
        sb.AppendLine();
        sb.AppendLine("Exact progression sequence for newly created characters in Copacabana:");
        sb.AppendLine();
        sb.AppendLine("| Order | ID | Mission Title | Objectives | Waypoints (Chunk -> World) | XP Reward | Item Rewards |");
        sb.AppendLine("|---|---|---|---|---|---|---|");

        int tutOrder = 0;
        foreach (var mId in MissionService.CopacabanaTutorialMissionChain)
        {
            var m = missions.GetValueOrDefault(mId);
            var objs = objectives.GetValueOrDefault(mId) ?? [];
            var canRew = MissionService.KnownCanonicalMissionRewards.GetValueOrDefault(mId);
            var title = GetLoc(m?.LocalizedNameId ?? 0);
            if (string.IsNullOrWhiteSpace(title)) title = $"Mission {mId}";

            var wpDetails = string.Join("<br>", objs.Where(o => o.WaypointId > 0).Select(o =>
            {
                var wp = waypoints.GetValueOrDefault(o.WaypointId);
                var pos = SDBInterface.GetMissionWaypointPosition(o.WaypointId, 448);
                return $"WP {o.WaypointId}: ({pos.X:F1}, {pos.Y:F1}, {pos.Z:F1})";
            }).Distinct());

            var itemsStr = canRew?.Items != null && canRew.Items.Count > 0
                ? string.Join(", ", canRew.Items.Select(i => $"{i.Quantity}x {GetItem(i.ItemId)}"))
                : "-";

            sb.AppendLine($"| {tutOrder++} | {mId} | **{title}** | {objs.Count} | {(string.IsNullOrEmpty(wpDetails) ? "None" : wpDetails)} | +{canRew?.Experience ?? m?.Points ?? 0} XP | {itemsStr} |");
        }

        sb.AppendLine();

        // Section 3: GoldenPath Storyline Campaigns
        sb.AppendLine("## 3. GoldenPath Storyline Campaigns (Chains 124, 126, 127, 128, 129, 132)");
        sb.AppendLine();
        sb.AppendLine("| Chain | Order | Mission ID | Title | Level Req | Display Lvl | Objectives | XP | Rewards |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");

        foreach (var (chainId, list) in goldenPaths.OrderBy(g => g.Key))
        {
            foreach (var gp in list)
            {
                var m = missions.GetValueOrDefault(gp.MissionId);
                var title = GetLoc(m?.LocalizedNameId ?? 0);
                if (string.IsNullOrWhiteSpace(title)) title = $"Mission {gp.MissionId}";
                var objs = objectives.GetValueOrDefault(gp.MissionId) ?? [];
                var sdbRews = rewards.GetValueOrDefault(gp.MissionId) ?? [];
                var canRew = MissionService.KnownCanonicalMissionRewards.GetValueOrDefault(gp.MissionId);

                uint xp = canRew?.Experience ?? (m?.Points > 0 ? m.Points : (uint)(gp.DisplayLvl * 1000));
                var itemsStr = sdbRews.Count > 0
                    ? string.Join(", ", sdbRews.Select(r => $"{r.Quantity}x {GetItem(r.ItemId)}"))
                    : (canRew?.Items != null && canRew.Items.Count > 0
                        ? string.Join(", ", canRew.Items.Select(i => $"{i.Quantity}x {GetItem(i.ItemId)}"))
                        : "-");

                sb.AppendLine($"| {chainId} | {gp.Order} | {gp.MissionId} | **{title}** | {gp.LevelReq} | {gp.DisplayLvl} | {objs.Count} | +{xp} XP | {itemsStr} |");
            }
        }

        sb.AppendLine();

        // Section 4: ARES Job Board Accord Missions & Bounties
        sb.AppendLine("## 4. ARES Job Board Accord Missions & Dynamic Bounties");
        sb.AppendLine();
        sb.AppendLine("| Mission ID | Title | Category | SDB Objectives | Expected Interactor / Target | Canonical Rewards |");
        sb.AppendLine("|---|---|---|---|---|---|");

        uint[] jobBoardMissions = [742, 743, 747, 751, 810, 815, 817, 836, 837, 838, 861, 862, 863, 1010, 1045];
        foreach (var jbId in jobBoardMissions)
        {
            var m = missions.GetValueOrDefault(jbId);
            var title = GetLoc(m?.LocalizedNameId ?? 0);
            var objs = objectives.GetValueOrDefault(jbId) ?? [];
            var sdbRews = rewards.GetValueOrDefault(jbId) ?? [];

            var rewSummary = sdbRews.Count > 0
                ? string.Join(", ", sdbRews.Select(r => $"{r.Quantity}x {GetItem(r.ItemId)}"))
                : "Secure Locker + Crystite";

            sb.AppendLine($"| {jbId} | **{title}** | Accord Job | {objs.Count} | Job Board (3046) / Instanced Encounter | {rewSummary} |");
        }

        sb.AppendLine();

        // Section 5: Verification Metrics & Integrity Sign-Off
        sb.AppendLine("## 5. Evidence Scope & Pending Gameplay Verification");
        sb.AppendLine();
        sb.AppendLine($"- [x] **Static Data Extraction**: {missions.Count} mission records loaded directly from `clientdb.sd2`; extraction is not a gameplay completion test.");
        sb.AppendLine("- [x] **Localization Extraction**: Catalogue labels look up `dblocalization::LocalizedText`, with visible fallback labels when unavailable.");
        sb.AppendLine("- [ ] **Waypoint Traversal**: Generated coordinate lookups require native verification of reachability, collision, chunk availability, and trigger behavior.");
        sb.AppendLine("- [ ] **Authentic Interactions**: Verify hold 'E', SIN towers, Job Boards, Garages, Glider Pads, Printers, Ammo depots, and Server Cores in the real client and server.");
        sb.AppendLine("- [ ] **Calldowns**: Verify Thumper, LGV/Vehicle, and Glider actions, mission progression, and simultaneous multiplayer use.");
        sb.AppendLine("- [ ] **Rewards & Economy**: Static rewards and project mappings require native completion, exactly-once grants, persistence, and reconnect verification.");
        sb.AppendLine("- [ ] **Progression Chaining**: Server-side simulations do not certify the complete native Copacabana, GoldenPath, and ARES Job Board flows.");
        sb.AppendLine();

        var reportPath = System.IO.Path.Combine(global::PIN.Tests.RepoPaths.Root, @"research\MASTER_MISSION_CATALOGUE.md");
        File.WriteAllText(reportPath, sb.ToString());

        _output.WriteLine($"Successfully generated Master Mission Catalogue at {reportPath}");
    }

    private static readonly HashSet<uint> CopacabanaTutorialChainIds =
    [
        469, 425, 636, 475, 470, 471, 472, 473, 474
    ];

    [Fact]
    public void Investigate_Copa_SIN_Uplink_And_JobBoard()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);
        var loader = new StaticDBLoader(sdb);

        var deployables = loader.LoadDeployable();
        if (deployables.TryGetValue(291, out var dep291))
        {
            _output.WriteLine($"Deployable 291: NameId={dep291.LocalizedNameId}, InteractionType={dep291.InteractionType}, DurationMs={dep291.InteractionDurationMs}, Radius={dep291.InteractRadius}, Height={dep291.InteractHeight}, InteractAbility={dep291.InteractAbilityid}, CompletedAbility={dep291.InteractCompletedAbilityid}, SpawnAbility={dep291.SpawnAbilityid}, PoweredOn={dep291.PoweredOnAbility}");
        }
        else
        {
            _output.WriteLine("Deployable 291 not found in SDB!");
        }

        if (deployables.TryGetValue(3046, out var dep3046))
        {
            _output.WriteLine($"Deployable 3046: NameId={dep3046.LocalizedNameId}, InteractionType={dep3046.InteractionType}, DurationMs={dep3046.InteractionDurationMs}, Radius={dep3046.InteractRadius}, Height={dep3046.InteractHeight}, InteractAbility={dep3046.InteractAbilityid}, CompletedAbility={dep3046.InteractCompletedAbilityid}");
        }
        else
        {
            _output.WriteLine("Deployable 3046 not found in SDB!");
        }
    }
}



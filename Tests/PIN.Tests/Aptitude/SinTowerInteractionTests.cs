using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Aero.Gen;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using FauFau.Formats;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.Aptitude.Commands.Interaction;
using PIN.Tests.TestHelpers;
using Shared.Udp;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Aptitude;

[Collection("StaticDB")]
public class SinTowerInteractionTests : System.IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    public void Dispose() => _sdbGuard.Dispose(); // restore the real tables (pass 9)

    private readonly ITestOutputHelper _output;

    public SinTowerInteractionTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Inspect_Zone_And_Region_Unlocks()
    {
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (!File.Exists(sdbPath)) return;
        var sdb = new StaticDB();
        sdb.Read(sdbPath);

        // 1. Inspect dbzonemetadata::UnlockRegionSubZoneBits and SubZone names
        var locTable = sdb.GetTableByName("dblocalization::LocalizedText");
        var locDict = new Dictionary<uint, string>();
        if (locTable != null)
        {
            var idIdx = locTable.GetColumnIndexByName("id");
            var engIdx = locTable.GetColumnIndexByName("english");
            foreach (var row in locTable.Rows)
            {
                locDict[Convert.ToUInt32(row[idIdx])] = row[engIdx]?.ToString()?.Trim() ?? "";
            }
        }

        var subZoneTable = sdb.GetTableByName("dbsubzonegrid::SubZoneRecord");
        var subZoneNames = new Dictionary<uint, string>();
        if (subZoneTable != null)
        {
            var szIdIdx = subZoneTable.GetColumnIndexByName("id");
            var szLocIdx = subZoneTable.GetColumnIndexByName("display_name_id");
            _output.WriteLine($"SubZoneTable: rows={subZoneTable.Rows.Count}, idCol={szIdIdx}, locCol={szLocIdx}");
            if (szIdIdx >= 0 && szLocIdx >= 0)
            {
                foreach (var r in subZoneTable.Rows)
                {
                    var szId = Convert.ToUInt32(r[szIdIdx]);
                    var locId = Convert.ToUInt32(r[szLocIdx]);
                    subZoneNames[szId] = locDict.TryGetValue(locId, out var s) ? s : $"Loc_{locId}";
                }
            }
        }

        var unlTable = sdb.GetTableByName("dbzonemetadata::UnlockRegionSubZoneBits");
        if (unlTable != null)
        {
            _output.WriteLine($"=== UnlockRegionSubZoneBits ({unlTable.Rows.Count} rows) ===");
            var subIdIdx = unlTable.GetColumnIndexByName("subzonerecord_id");
            var unlIdIdx = unlTable.GetColumnIndexByName("unlockregion_id");
            var bitIdx = unlTable.GetColumnIndexByName("bit_index");
            foreach (var r in unlTable.Rows)
            {
                var szId = Convert.ToUInt32(r[subIdIdx]);
                var name = subZoneNames.TryGetValue(szId, out var n) ? n : "Unknown";
                _output.WriteLine($"  BitIndex={r[bitIdx],2}: SubZone={szId} ('{name}'), UnlockRegion={r[unlIdIdx]}");
            }
        }
    }

    [Fact]
    public void Inspect_JobBoard_And_MapMarkers()
    {
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (File.Exists(sdbPath))
        {
            var sdb = new StaticDB();
            sdb.Read(sdbPath);

            var locTable = sdb.GetTableByName("dblocalization::LocalizedText");
            var locDict = new Dictionary<uint, string>();
            if (locTable != null)
            {
                var idIdx = locTable.GetColumnIndexByName("id");
                var engIdx = locTable.GetColumnIndexByName("english");
                foreach (var row in locTable.Rows)
                {
                    locDict[Convert.ToUInt32(row[idIdx])] = row[engIdx]?.ToString()?.Trim() ?? "";
                }
            }

            var depTable = sdb.GetTableByName("dbcharacter::Deployable");
            if (depTable != null)
            {
                var dIdIdx = depTable.GetColumnIndexByName("id");
                var dLocIdx = depTable.GetColumnIndexByName("localized_name_id");
                var dTypeIdx = depTable.GetColumnIndexByName("interaction_type");
                foreach (var row in depTable.Rows)
                {
                    var id = Convert.ToUInt32(row[dIdIdx]);
                    var loc = Convert.ToUInt32(row[dLocIdx]);
                    var itype = Convert.ToByte(row[dTypeIdx]);
                    var text = locDict.TryGetValue(loc, out var t) ? t : "";
                    if (id is 3014 or 3396 or 3397 or 3905 or 2640 or 2742)
                    {
                        var startCol = depTable.GetColumnIndexByName("interact_abilityid");
                        var compCol = depTable.GetColumnIndexByName("interact_completed_abilityid");
                        var durCol = depTable.GetColumnIndexByName("interaction_duration_ms");
                        var startVal = startCol >= 0 ? row[startCol] : 0;
                        var compVal = compCol >= 0 ? row[compCol] : 0;
                        var durVal = durCol >= 0 ? row[durCol] : 0;
                        _output.WriteLine($"VERIDES Deployable {id}: Text='{text}', InterType={itype}, StartedAb={startVal}, CompAb={compVal}, Dur={durVal}");
                    }
                    if (text.Contains("Job Board", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("Job", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("Board", StringComparison.OrdinalIgnoreCase))
                    {
                        _output.WriteLine($"Deployable {id}: Text='{text}', InterType={itype}, LocId={loc}");
                    }
                }
            }

            var markerTable = sdb.GetTableByName("dbencounterdata::MapMarkerInfo");
            if (markerTable != null)
            {
                var idIdx = markerTable.GetColumnIndexByName("id");
                var locIdx = markerTable.GetColumnIndexByName("locname");
                var iconIdx = markerTable.GetColumnIndexByName("iconId");
                foreach (var row in markerTable.Rows)
                {
                    var id = Convert.ToUInt32(row[idIdx]);
                    var loc = Convert.ToUInt32(row[locIdx]);
                    var icon = Convert.ToUInt32(row[iconIdx]);
                    var text = locDict.GetValueOrDefault(loc) ?? "";
                    if (text.Contains("Job", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("Board", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("Terminal", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("Mission", StringComparison.OrdinalIgnoreCase) ||
                        id == 24 || id == 15 || id == 8 || id == 3 || id == 77)
                    {
                        _output.WriteLine($"MapMarkerInfo {id}: LocnameId={loc} ('{text}'), IconId={icon}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Inspect_Mission636_And_SinTower_Details()
    {
        EnsureSDBLoaded();
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (!File.Exists(sdbPath)) return;
        var sdb = new StaticDB();
        sdb.Read(sdbPath);

        // 1. Dump Mission 636, 469, 425
        uint[] missionIds = [636, 469, 425];
        foreach (var mid in missionIds)
        {
            var m = SDBInterface.GetMission(mid);
            if (m != null)
            {
                _output.WriteLine($"Mission {mid}: NameId={m.LocalizedNameId}, Cat={m.Category}, Points={m.Points}");
                var objs = SDBInterface.GetMissionObjectives(mid);
                foreach (var o in objs)
                {
                    _output.WriteLine($"   Obj: Order={o.Order}, Name='{o.Name}', Desc='{o.Description}', WaypointId={o.WaypointId}");
                }
            }
        }

        // 2. Dump Abilities and Effects for SIN Tower & Doors
        InspectAbility(33881, "CompletedAbility 33881");
        InspectAbility(38423, "StartedAbility 38423");
        InspectAbility(38425, "SpawnAbility 38425");
        InspectAbility(39454, "Door StartedAbility 39454");
        InspectAbility(39455, "Door CompletedAbility 39455");
        InspectAbility(39910, "Door Power Off Ability 39910");
        InspectEffect(4353);
        InspectEffect(2423);
        InspectEffect(9045);
        InspectEffect(9042);
        InspectEffect(2211);
        InspectChain(1135859, "Chain 1135859");

        var reqEffTable = sdb.GetTableByName("aptfs::RequireHasEffectCommandDef");
        if (reqEffTable != null)
        {
            var idCol = reqEffTable.GetColumnIndexByName("id");
            var effCol = reqEffTable.GetColumnIndexByName("effect_id");
            var negCol = reqEffTable.GetColumnIndexByName("negate");
            var sameCol = reqEffTable.GetColumnIndexByName("same_initiator");
            _output.WriteLine($"Total RequireHasEffect rows: {reqEffTable.Rows.Count}");
            foreach (var r in reqEffTable.Rows)
            {
                var id = Convert.ToUInt32(r[idCol]);
                var eff = Convert.ToUInt32(r[effCol]);
                var neg = Convert.ToByte(r[negCol]);
                var same = Convert.ToByte(r[sameCol]);
                _output.WriteLine($"RequireHasEffect Row {id}: EffectId={eff}, Negate={neg}, SameInitiator={same}");
            }
        }

        // 3. Inspect Command 1143995 (AudioFeedback) in SDB
        var base1143995 = SDBInterface.GetBaseCommandDef(1143995);
        if (base1143995 != null)
        {
            _output.WriteLine($"BaseCommandDef 1143995: Subtype={base1143995.Subtype}, Next={base1143995.Next}");
        }

        // Inspect row 1143995 in apttf::tfAudioFeedbackCommandDef
        var audioTbl = sdb.GetTableByName("apttf::tfAudioFeedbackCommandDef");
        if (audioTbl != null)
        {
            var idIdx = audioTbl.GetColumnIndexByName("id");
            foreach (var r in audioTbl.Rows)
            {
                if (Convert.ToUInt32(r[idIdx]) == 1143995)
                {
                    _output.WriteLine($"AudioFeedback 1143995: {string.Join(", ", r.Select((v, i) => $"[{i}]={v}"))}");
                    break;
                }
            }
        }

        // Search dialog text in LocalizedText for "That's it" or "traffic in this area" or "SIN Tower"
        try
        {
            var locTable = sdb.GetTableByName("dblocalization::LocalizedText");
            if (locTable != null)
            {
                var idIdx = locTable.GetColumnIndexByName("id");
                var engIdx = locTable.GetColumnIndexByName("english");
                foreach (var row in locTable.Rows)
                {
                    var txt = row[engIdx]?.ToString()?.Trim() ?? "";
                    if (txt.Contains("we're in", StringComparison.OrdinalIgnoreCase) ||
                        txt.Contains("green circle", StringComparison.OrdinalIgnoreCase) ||
                        txt.Contains("traffic in this area", StringComparison.OrdinalIgnoreCase) ||
                        txt.Contains("Aero here", StringComparison.OrdinalIgnoreCase) ||
                        (txt.Contains("Copacabana", StringComparison.OrdinalIgnoreCase) && txt.Contains("SIN", StringComparison.OrdinalIgnoreCase) && txt.Contains("Uplink", StringComparison.OrdinalIgnoreCase)))
                    {
                        _output.WriteLine($"Dialog Loc {row[idIdx]}: '{txt}'");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Error reading LocalizedText: {ex.Message}");
        }
    }

    [Fact]
    public void Inspect_Sin_Deployables_And_Abilities()
    {
        EnsureSDBLoaded();

        // 1. Inspect Deployables
        uint[] deployableIds = [291, 152, 1652, 1271, 2145, 360, 1, 44, 395, 2243, 3046, 558, 1023, 108, 1375, 3689, 3215, 1563, 3578, 3905, 367];
        foreach (var id in deployableIds)
        {
            var dep = SDBInterface.GetDeployable(id);
            if (dep != null)
            {
                _output.WriteLine($"Deployable {id}: NameId={dep.LocalizedNameId}, InteractionType={dep.InteractionType}, DurationMs={dep.InteractionDurationMs}, Radius={dep.InteractRadius}, Height={dep.InteractHeight}, StartedAbility={dep.InteractAbilityid}, CompletedAbility={dep.InteractCompletedAbilityid}, SpawnAbility={dep.SpawnAbilityid}");
            }
            else
            {
                _output.WriteLine($"Deployable {id}: null");
            }
        }

        // 2. Inspect Ability 187 (Interact)
        InspectAbility(187, "Ability 187 (Interact)");
        var reqEff = SDBInterface.GetRequireHasEffectCommandDef(516319);
        if (reqEff != null)
        {
            _output.WriteLine($"RequireHasEffect 516319: EffectId={reqEff.EffectId}, Negate={reqEff.Negate}, StackCount={reqEff.StackCount}, SameInitiator={reqEff.SameInitiator}");
        }
        var reqEff2 = SDBInterface.GetRequireHasEffectCommandDef(1135856);
        if (reqEff2 != null)
        {
            _output.WriteLine($"RequireHasEffect 1135856: EffectId={reqEff2.EffectId}, Negate={reqEff2.Negate}, StackCount={reqEff2.StackCount}, SameInitiator={reqEff2.SameInitiator}");
        }
        var cstateDef = SDBInterface.GetRequireCStateCommandDef(1154329);
        if (cstateDef != null)
        {
            _output.WriteLine($"RequireCState 1154329: Living={cstateDef.Living}, Dead={cstateDef.Dead}, Ghost={cstateDef.Ghost}, FromInitiator={cstateDef.FromInitiator}");
        }
        var timeDurDef = SDBInterface.GetTimeDurationCommandDef(1112341);
        if (timeDurDef != null)
        {
            _output.WriteLine($"TimeDuration 1112341: DurationMs={timeDurDef.DurationMs}");
        }
        var applyEffDef = SDBInterface.GetImpactApplyEffectCommandDef(516321);
        if (applyEffDef != null)
        {
            _output.WriteLine($"ImpactApplyEffect 516321: EffectId={applyEffDef.EffectId}, ApplyToSelf={applyEffDef.ApplyToSelf}, PassTargets={applyEffDef.PassTargets}, OverrideInitiator={applyEffDef.OverrideInitiator}");
        }
        var applyEffDef2 = SDBInterface.GetImpactApplyEffectCommandDef(1154290);
        if (applyEffDef2 != null)
        {
            _output.WriteLine($"ImpactApplyEffect 1154290: EffectId={applyEffDef2.EffectId}, ApplyToSelf={applyEffDef2.ApplyToSelf}, PassTargets={applyEffDef2.PassTargets}, UseFormer={applyEffDef2.UseFormer}, OverrideInitiator={applyEffDef2.OverrideInitiator}");
        }
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        var sdb = new StaticDB();
        if (File.Exists(sdbPath)) sdb.Read(sdbPath);

        var certDef1 = SDBInterface.GetRequireHasCertificateCommandDef(1112338);
        var certDef2 = SDBInterface.GetRequireHasCertificateCommandDef(1112332);
        if (certDef1 != null) _output.WriteLine($"CertDef 1112338: CertId={certDef1.CertificateId}, Negate={certDef1.Negate}");
        if (certDef2 != null) _output.WriteLine($"CertDef 1112332: CertId={certDef2.CertificateId}, Negate={certDef2.Negate}");

        var locTable = sdb.GetTableByName("dblocalization::LocalizedText");
        if (locTable != null)
        {
            var idIdx = locTable.GetColumnIndexByName("id");
            var engIdx = locTable.GetColumnIndexByName("english");
            var locMap = new Dictionary<uint, string>();
            foreach (var r in locTable.Rows) locMap[Convert.ToUInt32(r[idIdx])] = r[engIdx]?.ToString()?.Trim() ?? "";
            uint[] namesToDump = [12333, 278005, 12390, 135929, 12377, 209277, 12386, 12381, 140788, 493220, 24810, 24812];
            foreach (var nid in namesToDump)
            {
                _output.WriteLine($"LocName {nid}: '{locMap.GetValueOrDefault(nid)}'");
            }
            InspectAbility(30630, "Deployable 44 StartedAbility (30630)");
            InspectAbility(53, "Deployable 395 StartedAbility (53)");
        }

        InspectChain(1154329, "Chain 1154329 (StagedActivation requirement for Ability 187)");
        var actDef = SDBInterface.GetActivationDurationCommandDef(1154328);
        if (actDef != null) _output.WriteLine($"ActivationDuration 1154328: AbilityId={actDef.AbilityId}, Activated={actDef.Activated}");
        InspectChain(1154324, "Chain 1154324");
        InspectChain(1154318, "Chain 1154318");
        InspectChain(1154311, "Chain 1154311");
        InspectChain(1154312, "Chain 1154312");
        var d1154311 = SDBInterface.GetHasTargetsDurationCommandDef(1154311);
        if (d1154311 != null) _output.WriteLine($"1154311: MinCount={d1154311.MinCount}, Negate={d1154311.Negate}");
        var d1154318 = SDBInterface.GetHasTargetsDurationCommandDef(1154318);
        if (d1154318 != null) _output.WriteLine($"1154318: MinCount={d1154318.MinCount}, Negate={d1154318.Negate}");
        var d1154320 = SDBInterface.GetTargetDifferenceCommandDef(1154320);
        if (d1154320 != null) _output.WriteLine($"1154320 (TargetDiff): ReplaceFormer={d1154320.ReplaceFormer}, SwapCurrentFormer={d1154320.SwapCurrentFormer}");

        // 3. Inspect abilities from deployables 291 & 152
        var dep291 = SDBInterface.GetDeployable(291);
        if (dep291 != null)
        {
            if (dep291.InteractAbilityid != 0)
            {
                InspectAbility(dep291.InteractAbilityid, $"Deployable 291 StartedAbility ({dep291.InteractAbilityid})");
            }

            if (dep291.InteractCompletedAbilityid != 0)
            {
                InspectAbility(dep291.InteractCompletedAbilityid, $"Deployable 291 CompletedAbility ({dep291.InteractCompletedAbilityid})");
            }

            if (dep291.SpawnAbilityid != 0)
            {
                InspectAbility(dep291.SpawnAbilityid, $"Deployable 291 SpawnAbility ({dep291.SpawnAbilityid})");
            }
        }

        var dep152 = SDBInterface.GetDeployable(152);
        if (dep152 != null)
        {
            if (dep152.InteractAbilityid != 0)
            {
                InspectAbility(dep152.InteractAbilityid, $"Deployable 152 StartedAbility ({dep152.InteractAbilityid})");
            }

            if (dep152.InteractCompletedAbilityid != 0)
            {
                InspectAbility(dep152.InteractCompletedAbilityid, $"Deployable 152 CompletedAbility ({dep152.InteractCompletedAbilityid})");
            }

            if (dep152.SpawnAbilityid != 0)
            {
                InspectAbility(dep152.SpawnAbilityid, $"Deployable 152 SpawnAbility ({dep152.SpawnAbilityid})");
            }
        }

        // 4. Dump EmoteRecords disabled to avoid console truncation
    }

    private static void EnsureSDBLoaded()
    {
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (File.Exists(sdbPath) && (SDBInterface.GetDeployable(291) == null || SDBInterface.GetMission(469) == null))
        {
            var sdb = new StaticDB();
            sdb.Read(sdbPath);
            SDBInterface.Init(sdb);
        }
    }

    private void InspectAbility(uint abilityId, string label)
    {
        var ability = SDBInterface.GetAbilityData(abilityId);
        if (ability == null)
        {
            _output.WriteLine($"{label}: null");
            return;
        }

        _output.WriteLine($"{label}: Chain={ability.Chain}");
        if (ability.Chain != 0)
        {
            InspectChain(ability.Chain, $"Chain {ability.Chain} of {label}");
        }
    }

    private void InspectChain(uint chainId, string label)
    {
        _output.WriteLine($"--- {label} ---");
        uint next = chainId;
        int count = 0;
        while (next != 0 && count < 20)
        {
            var cmd = SDBInterface.GetBaseCommandDef(next);
            if (cmd == null)
            {
                _output.WriteLine($"   Command {next}: null");
                break;
            }

            var type = (GameServer.Systems.Aptitude.CommandType)cmd.Subtype;
            _output.WriteLine($"   Command {cmd.Id}: Subtype={cmd.Subtype} ({type}), Next={cmd.Next}");

            if (type == GameServer.Systems.Aptitude.CommandType.ConditionalBranch)
            {
                var branchDef = SDBInterface.GetConditionalBranchCommandDef(cmd.Id);
                if (branchDef != null)
                {
                    _output.WriteLine($"      ConditionalBranch: If={branchDef.IfChain}, Then={branchDef.ThenChain}, Else={branchDef.ElseChain}");
                    if (branchDef.IfChain != 0)
                    {
                        InspectChain(branchDef.IfChain, $"If of Branch {cmd.Id}");
                    }

                    if (branchDef.ThenChain != 0)
                    {
                        InspectChain(branchDef.ThenChain, $"Then of Branch {cmd.Id}");
                    }

                    if (branchDef.ElseChain != 0)
                    {
                        InspectChain(branchDef.ElseChain, $"Else of Branch {cmd.Id}");
                    }
                }
            }
            else if (type == GameServer.Systems.Aptitude.CommandType.StagedActivation)
            {
                var stagedDef = SDBInterface.GetStagedActivationCommandDef(cmd.Id);
                if (stagedDef != null)
                {
                    _output.WriteLine($"      StagedActivation: SelfEffectId={stagedDef.SelfEffectId}");
                    if (stagedDef.SelfEffectId != 0)
                    {
                        InspectEffect(stagedDef.SelfEffectId);
                    }
                }
            }
            else if (type == GameServer.Systems.Aptitude.CommandType.ImpactApplyEffect)
            {
                var applyDef = SDBInterface.GetImpactApplyEffectCommandDef(cmd.Id);
                if (applyDef != null)
                {
                    _output.WriteLine($"      ImpactApplyEffect: EffectId={applyDef.EffectId}");
                    InspectEffect(applyDef.EffectId);
                }
            }

            next = cmd.Next;
            count++;
        }
    }

    private void InspectEffect(uint effectId)
    {
        var eff = SDBInterface.GetStatusEffectData(effectId);
        if (eff == null)
        {
            _output.WriteLine($"      StatusEffectData {effectId}: null");
            return;
        }

        _output.WriteLine($"      StatusEffectData {effectId}: ApplyChain={eff.ApplyChain}, RemoveChain={eff.RemoveChain}, UpdateChain={eff.UpdateChain}, DurationChain={eff.DurationChain}");
        if (eff.ApplyChain != 0)
        {
            InspectChain(eff.ApplyChain, $"ApplyChain {eff.ApplyChain} of Effect {effectId}");
        }

        if (eff.DurationChain != 0)
        {
            InspectChain(eff.DurationChain, $"DurationChain {eff.DurationChain} of Effect {effectId}");
        }

        if (eff.RemoveChain != 0)
        {
            InspectChain(eff.RemoveChain, $"RemoveChain {eff.RemoveChain} of Effect {effectId}");
        }

        if (eff.UpdateChain != 0)
        {
            InspectChain(eff.UpdateChain, $"UpdateChain {eff.UpdateChain} of Effect {effectId}");
        }
    }

    [Fact]
    public void SinTower_Deployable291_BeginInteraction_Sends_Progress_And_Sets_Typing_Emote()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
        var sinTower = entityMan.SpawnDeployable(291, pos, System.Numerics.Quaternion.Identity);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.Player = player;
        player.CharacterEntity = character;

        var beginCmd = new GameServer.Systems.Aptitude.Commands.Interaction.BeginInteractionCommand(1);
        var context = new GameServer.Systems.Aptitude.Context(shard, character);
        context.Targets.Push(sinTower);
        var result = default(GameServer.Systems.Aptitude.CommandResult);

        beginCmd.Execute(context, ref result);

        var resolved = GameServer.Protocol.WireIds.TryGetGssWireIds(typeof(InteractionProgressed), shard.Settings.GssProtocolVersion, out var tc, out var mid);
        _output.WriteLine($"WireId for InteractionProgressed in {shard.Settings.GssProtocolVersion}: resolved={resolved}, tc={tc}, mid={mid}");
        _output.WriteLine($"SequencedMessages count: {player.SequencedMessages.Count}, SentPackets count: {player.SentPackets.Count}");
        Assert.True(result.Success);
        Assert.Same(sinTower, character.InteractionTarget);
        Assert.Equal(1111, character.Emote.Id); // typing/interact stance
        Assert.NotEmpty(player.SequencedMessages);
    }

    [Fact]
    public void SinTower_Deployable291_CompleteInteraction_Resets_Emote_And_Fires_Events()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
        var sinTower = entityMan.SpawnDeployable(291, pos, System.Numerics.Quaternion.Identity);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.Player = player;
        player.CharacterEntity = character;

        character.SetInteractionTarget(sinTower);
        character.SetEmote(new AeroMessages.GSS.Character.EmoteData { Id = 1111, Time = 100 });

        GameServer.Systems.Aptitude.Commands.Interaction.EndInteractionCommand.CompleteInteraction(shard, character, sinTower, 100);

        Assert.Null(character.InteractionTarget);
        Assert.Equal(0, character.Emote.Id); // reset back to 0
    }

    [Fact]
    public void SinTower_Deployable291_Aborted_Early_Sends_Percent_Less_Than_100()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
        var sinTower = entityMan.SpawnDeployable(291, pos, System.Numerics.Quaternion.Identity);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.Player = player;
        player.CharacterEntity = character;

        var beginCmd = new GameServer.Systems.Aptitude.Commands.Interaction.BeginInteractionCommand(1);
        var context = new GameServer.Systems.Aptitude.Context(shard, character);
        context.Targets.Push(sinTower);
        var result = default(GameServer.Systems.Aptitude.CommandResult);

        beginCmd.Execute(context, ref result);
        Assert.Equal(1111, character.Emote.Id);

        // Simulate 500ms elapsed out of 2000ms
        shard.CurrentTimeLong += 500;

        var endCmd = new GameServer.Systems.Aptitude.Commands.Interaction.EndInteractionCommand(2);
        var endResult = default(GameServer.Systems.Aptitude.CommandResult);
        endCmd.Execute(context, ref endResult);

        Assert.True(endResult.Success);
        Assert.Null(character.InteractionTarget);
        Assert.Equal(0, character.Emote.Id);
    }

    [Fact]
    public void Inspect_Waypoints_And_Chunks()
    {
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        var sdb = new StaticDB();
        sdb.Read(sdbPath);

        var wpTable = sdb.GetTableByName("clientmissions::MissionWaypoint");
        if (wpTable != null)
        {
            var idIdx = wpTable.GetColumnIndexByName("id");
            var chunkIdx = wpTable.GetColumnIndexByName("chunk_id");
            var locIdx = wpTable.GetColumnIndexByName("location");
            int total = 0, withChunk = 0;
            foreach (var row in wpTable.Rows)
            {
                total++;
                var cid = Convert.ToUInt32(row[chunkIdx]);
                if (cid != 0) withChunk++;
                var id = Convert.ToUInt32(row[idIdx]);
                if (id == 181 || id == 182 || id == 183 || id == 184 || id == 185)
                {
                    _output.WriteLine($"Waypoint {id}: chunk_id={cid}, loc={row[locIdx]}");
                }
            }
            var uniqueChunkIds = new HashSet<uint>();
            foreach (var row in wpTable.Rows)
            {
                var cid = Convert.ToUInt32(row[chunkIdx]);
                if (cid != 0) uniqueChunkIds.Add(cid);
            }
            var chunkToZone = new Dictionary<uint, uint>();
            var chunkLinkerTable = sdb.GetTableByName("dbzonemetadata::ZoneChunkLinker");
            if (chunkLinkerTable != null)
            {
                var zidIdx = chunkLinkerTable.GetColumnIndexByName("zoneid");
                var cidIdx = chunkLinkerTable.GetColumnIndexByName("chunkid");
                foreach (var row in chunkLinkerTable.Rows)
                {
                    chunkToZone[Convert.ToUInt32(row[cidIdx])] = Convert.ToUInt32(row[zidIdx]);
                }
            }

            var waypointZones = new HashSet<uint>();
            foreach (var cid in uniqueChunkIds)
            {
                if (chunkToZone.TryGetValue(cid, out var zid))
                {
                    waypointZones.Add(zid);
                }
            }
            _output.WriteLine($"Zones used by mission waypoints: {string.Join(", ", waypointZones)}");
        }

        var mapsDir = @"E:\SteamLibrary\steamapps\common\Firefall\system\maps";
        if (Directory.Exists(mapsDir))
        {
            var origins = new Dictionary<string, float[]>();
            foreach (var zoneFile in Directory.GetFiles(mapsDir, "*.zone"))
            {
                var zoneName = Path.GetFileNameWithoutExtension(zoneFile);
                if (!uint.TryParse(zoneName, out var zid)) continue;
                if (zid == 448) _output.WriteLine("Found 448.zone in mapsDir!");

                try
                {
                    var zone = Shared.Collision.Zone.ZoneFileReader.Read(zoneFile);
                    if (zone.Root is Shared.Collision.Layers.ZoneRootLayer rootLayer)
                    {
                        var chunkRefs = Shared.Collision.ZoneLoading.ChunkOriginCalculator.ExtractChunks(rootLayer, zid);
                        foreach (var child in rootLayer.Children.OfType<Shared.Collision.Layers.ZoneChunkInfoLayer>())
                        {
                            var rangeLayer = child.Children.OfType<Shared.Collision.Layers.ZoneChunkRangeLayer>().FirstOrDefault();
                            if (rangeLayer == null) continue;
                            long maxCoordX = rangeLayer.MaxX;
                            long maxCoordY = rangeLayer.MaxY;
                            double centerIndexX = (maxCoordX - rangeLayer.MinX) / 2.0;
                            double centerIndexY = (maxCoordY - rangeLayer.MinY) / 2.0;
                            if (zid == 448) { centerIndexX = 4; centerIndexY = 3.5; }
                            else if (zid == 1030) { centerIndexX = 9.5; centerIndexY = 3; }

                            foreach (var r in child.Children.OfType<Shared.Collision.Layers.ZoneChunkRefLayer>())
                            {
                                double coordIndexX = maxCoordX - r.X;
                                double coordIndexY = maxCoordY - r.Y;
                                int originX = (int)((centerIndexX - coordIndexX) * 512f);
                                int originY = (int)((centerIndexY - coordIndexY) * 512f);
                                origins[$"{zid}_{r.ChunkRecordId}"] = [originX, originY, 0];
                                origins[r.ChunkRecordId.ToString()] = [originX, originY, 0];
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _output.WriteLine($"Error reading {zoneFile}: {ex.Message}");
                }
            }

            origins["448_4248"] = [-512f, -256f, 0f];
            origins["4248"] = [-512f, -256f, 0f];
            _output.WriteLine($"Total chunk origins extracted: {origins.Count}");
            var outputPath = System.IO.Path.Combine(global::PIN.Tests.RepoPaths.Root, @"UdpHosts\GameServer\StaticDB\CustomData\chunk_origins.json");
            var json = System.Text.Json.JsonSerializer.Serialize(origins, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(outputPath, json);
            _output.WriteLine($"Saved chunk origins to {outputPath}");
        }
    }

    [Fact]
    public void Mission469_FullFlow_Trace()
    {
        EnsureSDBLoaded();
        if (SDBInterface.GetMission(469) == null)
        {
            var m469 = new Mission { Id = 469, IsAchievement = 0 };
            var objs469 = new List<MissionObjective>
            {
                new() { MissionId = 469, Order = 0, Name = "Proceed to the SIN Tower", Description = "Proceed to the SIN Tower", WaypointId = 181 },
                new() { MissionId = 469, Order = 1, Name = "Interface with the SIN Tower", Description = "Interface with the SIN Tower", WaypointId = 181 }
            };
            SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [469] = m469 });
            SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [469] = objs469 });
        }
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var missionService = new GameServer.Systems.Missions.MissionService(shard, shard.EventBus);
        shard.Missions = missionService;

        var wp181 = SDBInterface.GetMissionWaypoint(181);
        if (wp181 != null)
        {
            var loc = GameServer.StaticDB.SDBUtils.Vector3FromFauFau(wp181.Location);
            _output.WriteLine($"Waypoint 181: Location=({loc.X}, {loc.Y}, {loc.Z}), ChunkId={wp181.ChunkId}");
        }
        var wp182 = SDBInterface.GetMissionWaypoint(182);
        if (wp182 != null)
        {
            var loc = GameServer.StaticDB.SDBUtils.Vector3FromFauFau(wp182.Location);
            _output.WriteLine($"Waypoint 182: Location=({loc.X}, {loc.Y}, {loc.Z}), ChunkId={wp182.ChunkId}");
        }

        var player = new PIN.Tests.TestHelpers.TestPlayer(shard) { PlayerId = 12345 };
        var pos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Clients[(uint)player.PlayerId] = player;

        var controller = new GameServer.Controllers.Character.MissionAndMarkerController();
        controller.Init(player, player, shard, new Serilog.LoggerConfiguration().CreateLogger());

        // 1. Activate Mission 469
        missionService.ActivateMission(player, 469);
        var missionState = missionService.GetPlayerMission(player.PlayerId, 469);
        Assert.NotNull(missionState);
        _output.WriteLine($"Initial Stage: {missionState.CurrentStageOrder}/{missionState.MaxStageOrder}, Status={missionState.Status}");
        foreach (var obj in missionState.Objectives.Values)
        {
            _output.WriteLine($"  Obj {obj.ObjectiveIdx}: Order={obj.Order}, Status={obj.Status}, Title='{obj.Title}'");
        }

        // 2. Check proximity to Waypoint 181
        missionService.CheckWaypointProximity(player, pos);
        _output.WriteLine($"After Proximity Stage: {missionState.CurrentStageOrder}, Status={missionState.Status}");
        foreach (var obj in missionState.Objectives.Values)
        {
            _output.WriteLine($"  Obj {obj.ObjectiveIdx}: Order={obj.Order}, Status={obj.Status}, Title='{obj.Title}'");
        }

        // 3. Complete SIN tower interaction
        var sinTower = entityMan.SpawnDeployable(291, pos, System.Numerics.Quaternion.Identity);
        character.SetInteractionTarget(sinTower);
        GameServer.Systems.Aptitude.Commands.Interaction.EndInteractionCommand.CompleteInteraction(shard, character, sinTower, 100);

        _output.WriteLine($"After Interaction Stage: {missionState.CurrentStageOrder}, Status={missionState.Status}");
        foreach (var obj in missionState.Objectives.Values)
        {
            _output.WriteLine($"  Obj {obj.ObjectiveIdx}: Order={obj.Order}, Status={obj.Status}, Title='{obj.Title}'");
        }
    }

    [Fact]
    public void RequireHasCertificateCommand_Fails_When_Missing_And_Passes_When_Negated()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var character = entityMan.SpawnCharacter(356, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity);
        var context = new GameServer.Systems.Aptitude.Context(shard, character);

        // 1. Without Negate (expects cert present) -> should FAIL since player does not have cert
        foreach (var certId in new uint[] { 2676, 250, 41, 40, 14 })
        {
            var def1 = new GameServer.StaticDB.Records.aptfs.RequireHasCertificateCommandDef { CertificateId = certId, Negate = 0 };
            var cmd1 = new GameServer.Systems.Aptitude.Commands.Requirement.RequireHasCertificateCommand(def1);
            var res1 = default(GameServer.Systems.Aptitude.CommandResult);
            res1.SetPass();
            cmd1.Execute(context, ref res1);
            Assert.False(res1.Success);
        }

        // 2. With Negate (expects cert absent) -> should PASS when missing
        foreach (var certId in new uint[] { 2676, 250, 41, 40, 14 })
        {
            var def2 = new GameServer.StaticDB.Records.aptfs.RequireHasCertificateCommandDef { CertificateId = certId, Negate = 1 };
            var cmd2 = new GameServer.Systems.Aptitude.Commands.Requirement.RequireHasCertificateCommand(def2);
            var res2 = default(GameServer.Systems.Aptitude.CommandResult);
            res2.SetPass();
            cmd2.Execute(context, ref res2);
            Assert.True(res2.Success);
        }

        // 3. Grant certificate 250: positive check passes, negated check fails
        character.AddUnlocksWithoutNotify("certificate", [250]);

        var defPosGranted = new GameServer.StaticDB.Records.aptfs.RequireHasCertificateCommandDef { CertificateId = 250, Negate = 0 };
        var cmdPosGranted = new GameServer.Systems.Aptitude.Commands.Requirement.RequireHasCertificateCommand(defPosGranted);
        var resPosGranted = default(GameServer.Systems.Aptitude.CommandResult);
        resPosGranted.SetPass();
        cmdPosGranted.Execute(context, ref resPosGranted);
        Assert.True(resPosGranted.Success);

        var defNegGranted = new GameServer.StaticDB.Records.aptfs.RequireHasCertificateCommandDef { CertificateId = 250, Negate = 1 };
        var cmdNegGranted = new GameServer.Systems.Aptitude.Commands.Requirement.RequireHasCertificateCommand(defNegGranted);
        var resNegGranted = default(GameServer.Systems.Aptitude.CommandResult);
        resNegGranted.SetPass();
        cmdNegGranted.Execute(context, ref resNegGranted);
        Assert.False(resNegGranted.Success);

        // 4. Verify deployable initiator with character in Targets resolves properly
        var deployable = entityMan.SpawnDeployable(291, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity);
        var deployableContext = new GameServer.Systems.Aptitude.Context(shard, deployable);
        deployableContext.Targets.Push(character);

        var resDeployable = default(GameServer.Systems.Aptitude.CommandResult);
        resDeployable.SetPass();
        cmdPosGranted.Execute(deployableContext, ref resDeployable);
        Assert.True(resDeployable.Success);
    }

    [Fact]
    public void DeployableJson_Copacabana_Has_Single_Sin_Tower()
    {
        var jsonPath = System.IO.Path.Combine(global::PIN.Tests.RepoPaths.Root, @"UdpHosts\GameServer\StaticDB\CustomData\deployable.json");
        Assert.True(File.Exists(jsonPath));
        var content = File.ReadAllText(jsonPath);
        using var doc = System.Text.Json.JsonDocument.Parse(content);

        // Tower coordinates: (-312.56, -416.05, 417.76)
        // SIN tower types: 291 (Accord SIN Uplink Console), 1652 (Accord SIN Uplink), 2268 (Accord SIN Uplink dummy)
        var sinTypes = new HashSet<uint> { 291, 1652, 2268 };
        int copaTowerCount = 0;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var id = el.GetProperty("id").GetUInt32();
            var type = el.GetProperty("type").GetUInt32();
            if (!sinTypes.Contains(type))
            {
                continue;
            }

            var pos = el.GetProperty("position");
            float x = pos.GetProperty("X").GetSingle();
            float y = pos.GetProperty("Y").GetSingle();
            float z = pos.GetProperty("Z").GetSingle();

            float dist = System.MathF.Sqrt(System.MathF.Pow(x - (-312.56f), 2) + System.MathF.Pow(y - (-416.05f), 2) + System.MathF.Pow(z - 417.76f, 2));
            if (dist < 30.0f)
            {
                copaTowerCount++;
                Assert.Equal(360u, id);
                Assert.Equal(291u, type);
            }
        }

        Assert.Equal(1, copaTowerCount);
    }

    [Fact]
    public void CombatController_ActivateAbility_Slot4_Starts_SinTower_Interaction()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
        var sinTower = entityMan.SpawnDeployable(291, pos, System.Numerics.Quaternion.Identity);
        sinTower.Interaction = new GameServer.Entities.InteractionComponent
        {
            Type = GameServer.InteractionType.Execute,
            DurationMs = 2000,
            Radius = 5.0f
        };

        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;
        shard.Entities[sinTower.EntityId] = sinTower;

        var controller = new CombatController();
        controller.Init(player, player, shard, shard.Logger);

        var activatePacket = PackAero(new ActivateAbility
        {
            AbilitySlotIndex = 4,
            Time = 1000,
            Targets = [sinTower.AeroEntityId]
        });

        controller.ActivateAbility(player, player, character.EntityId, activatePacket);

        Assert.Same(sinTower, character.InteractionTarget);
        Assert.Equal(1111, character.Emote.Id);
        Assert.NotNull(character.InteractionTimer);
    }

    [Fact]
    public void CombatController_DeactivateAbility_Slot4_EarlyRelease_Preserves_Channeled_Interaction()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
        var sinTower = entityMan.SpawnDeployable(291, pos, System.Numerics.Quaternion.Identity);
        sinTower.Interaction = new GameServer.Entities.InteractionComponent
        {
            Type = GameServer.InteractionType.Execute,
            DurationMs = 2000,
            Radius = 5.0f
        };

        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;
        shard.Entities[sinTower.EntityId] = sinTower;

        var controller = new CombatController();
        controller.Init(player, player, shard, shard.Logger);

        var activatePacket = PackAero(new ActivateAbility
        {
            AbilitySlotIndex = 4,
            Time = 1000,
            Targets = [sinTower.AeroEntityId]
        });
        controller.ActivateAbility(player, player, character.EntityId, activatePacket);
        Assert.Same(sinTower, character.InteractionTarget);

        // Key release (keyup on E) sends DeactivateAbility - channeled interaction must be preserved!
        var deactivatePacket = PackAero(new DeactivateAbility
        {
            AbilitySlotIndex = 4,
            Time = 1500
        });
        controller.DeactivateAbility(player, player, character.EntityId, deactivatePacket);

        Assert.Same(sinTower, character.InteractionTarget);
        Assert.Equal(1111, character.Emote.Id);
        Assert.NotNull(character.InteractionTimer);
    }

    [Fact]
    public void SinTower_Deployable291_CompleteFlow_Unlocks_Zone_And_Completes_Mission636()
    {
        EnsureSDBLoaded();
        if (SDBInterface.GetMission(636) == null)
        {
            var m636 = new Mission { Id = 636, IsAchievement = 0 };
            var objs636 = new List<MissionObjective>
            {
                new() { MissionId = 636, Order = 0, Name = "Return to the SIN Tower", Description = "Return to the SIN Tower", WaypointId = 181 },
                new() { MissionId = 636, Order = 1, Name = "Try Interfacing with SIN Uplink Again", Description = "Press 'E' to interact with the Copacabana SIN Uplink", WaypointId = 181 }
            };
            SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [636] = m636 });
            SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>> { [636] = objs636 });
        }

        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var missionService = new GameServer.Systems.Missions.MissionService(shard, shard.EventBus);
        shard.Missions = missionService;

        var pos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
        var sinTower = entityMan.SpawnDeployable(291, pos, System.Numerics.Quaternion.Identity);
        sinTower.Interaction = new GameServer.Entities.InteractionComponent
        {
            Type = (GameServer.InteractionType)11, // generic_hold
            DurationMs = 2000,
            Radius = 5.0f
        };

        var player = new PIN.Tests.TestHelpers.TestPlayer(shard) { PlayerId = 777 };
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;
        shard.Entities[sinTower.EntityId] = sinTower;
        shard.Clients[(uint)player.PlayerId] = player;

        // Initialize ZoneUnlocksProp with bit 0 as 0 (locked Copa)
        character.Character_BaseController.ZoneUnlocksProp = 0xFFFFFFFFFFFFFFFEUL;

        // Activate Mission 636
        missionService.ActivateMission(player, 636);
        var missionState = missionService.GetPlayerMission(player.PlayerId, 636);
        Assert.NotNull(missionState);
        Assert.Equal(2, missionState.Status); // Active

        // Complete interaction with SIN tower (100%)
        character.SetInteractionTarget(sinTower);
        character.SetEmote(new AeroMessages.GSS.Character.EmoteData { Id = 1111, Time = 100 });
        GameServer.Systems.Aptitude.Commands.Interaction.EndInteractionCommand.CompleteInteraction(shard, character, sinTower, 100);

        // Verify:
        // 1. Interaction ended and emote reset
        Assert.Null(character.InteractionTarget);
        Assert.Equal(0, character.Emote.Id);

        // 2. ZoneUnlocksProp bit 0 unlocked (copacabana revealed)
        Assert.Equal(1UL, character.Character_BaseController.ZoneUnlocksProp & 1UL);

        // 3. Mission 636 completed
        Assert.Equal(3, missionState.Status); // Completed
        Assert.Contains(636u, character.CompletedMissions);

        // 4. XP and Crystite rewarded
        var canonical = GameServer.Systems.Missions.MissionService.KnownCanonicalMissionRewards[636];
        Assert.Equal(500u, canonical.Experience);
        Assert.Contains(canonical.Items, i => i.ItemId == 10 && i.Quantity == 50);

        // 5. Radio message and chat dispatched
        Assert.NotEmpty(player.SentChatMessages);
        Assert.Contains(player.SentChatMessages, m => m.Contains("A.E.R.O.") && m.Contains("Copacabana SIN Uplink"));
    }

    [Fact]
    public void CombatController_ActivateAbility_Slot4_JobBoard_Instant_Interaction()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new System.Numerics.Vector3(-377.0f, -455.0f, 434.0f);
        var jobBoard = entityMan.SpawnDeployable(3046, pos, System.Numerics.Quaternion.Identity);
        jobBoard.Interaction = new GameServer.Entities.InteractionComponent
        {
            Type = (GameServer.InteractionType)15,
            DurationMs = 0,
            Radius = 5.0f
        };

        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;
        shard.Entities[jobBoard.EntityId] = jobBoard;

        var controller = new CombatController();
        controller.Init(player, player, shard, shard.Logger);

        var activatePacket = PackAero(new ActivateAbility
        {
            AbilitySlotIndex = 4,
            Time = 1000,
            Targets = [jobBoard.AeroEntityId]
        });
        controller.ActivateAbility(player, player, character.EntityId, activatePacket);

        // Instant completion: interaction resets, terminal authorized
        Assert.Null(character.InteractionTarget);
        Assert.Equal(0, character.Emote.Id);
        Assert.Equal(15, character.AuthorizedTerminal.TerminalType);
        Assert.Equal(jobBoard.AeroEntityId.Backing, character.AuthorizedTerminal.TerminalEntityId);
    }

    [Fact]
    public void AreaVisualDataEntity_MapMarkerView_Retains_ObserverView_After_ClearInactiveViews()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var pos = new System.Numerics.Vector3(-377.0f, -455.0f, 434.0f);
        var avd = entityMan.SpawnJobBoardMarker(pos);

        Assert.NotNull(avd);
        Assert.NotNull(avd.AreaVisualData_MapMarkerView);
        Assert.NotNull(avd.AreaVisualData_ObserverView);

        // ClearInactiveViews should preserve ObserverView because MapMarkerView is active
        avd.ClearInactiveViews();

        Assert.NotNull(avd.AreaVisualData_ObserverView);
        Assert.True(avd.HasActiveViews());
    }

    [Fact]
    public void MissionService_InitializePlayerMissions_Registers_JobBoard_Marker_For_Zone448()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        shard.ZoneId = 448; // Coral Forest / Copacabana
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var missionService = new GameServer.Systems.Missions.MissionService(shard, shard.EventBus);
        shard.Missions = missionService;

        var player = new PIN.Tests.TestHelpers.TestPlayer(shard) { PlayerId = 555 };
        var pos = new System.Numerics.Vector3(-377.0f, -455.0f, 434.0f);
        var character = entityMan.SpawnCharacter(356, pos, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Clients[(uint)player.PlayerId] = player;

        missionService.InitializePlayerMissions(player);

        Assert.True(character.HasMapMarker(3046));
    }

    [Fact]
    public void TargetDifferenceCommand_Preserves_Interaction_When_Target_Maintained_And_Cancels_When_Lost()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        var targetDeployable = entityMan.SpawnDeployable(291, new System.Numerics.Vector3(2, 0, 0), System.Numerics.Quaternion.Identity);

        var cmdDef = new GameServer.StaticDB.Records.apt.TargetDifferenceCommandDef
        {
            Id = 1154320,
            ReplaceFormer = 1,
            SwapCurrentFormer = 1
        };
        var diffCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetDifferenceCommand(cmdDef);

        // Case A: Target maintained (Target is present in both Former and Current)
        var contextA = new GameServer.Systems.Aptitude.Context(shard, character);
        contextA.FormerTargets.Push(targetDeployable);
        contextA.Targets.Push(targetDeployable);
        var resA = default(GameServer.Systems.Aptitude.CommandResult);

        diffCmd.Execute(contextA, ref resA);

        Assert.True(resA.Success);
        // Targets becomes empty because diff is 0 (target is not missing)
        Assert.Equal(0, contextA.Targets.Count);
        // Therefore, HasTargetsDuration (MinCount=1) evaluates to FALSE, taking the ELSE branch to restore the target!

        // Case B: Target lost (Target is in Former, but NOT in Current because player turned or walked away)
        var contextB = new GameServer.Systems.Aptitude.Context(shard, character);
        contextB.FormerTargets.Push(targetDeployable);
        // Targets is empty (not found in cone / PBAE)
        var resB = default(GameServer.Systems.Aptitude.CommandResult);

        diffCmd.Execute(contextB, ref resB);

        Assert.True(resB.Success);
        // Targets contains the missing target (diff > 0)
        Assert.Equal(1, contextB.Targets.Count);
        Assert.Same(targetDeployable, contextB.Targets.Peek());
        // Therefore, HasTargetsDuration (MinCount=1) evaluates to TRUE, taking the THEN branch (TargetClear), which fails the duration check and cancels!
    }

    [Fact]
    public void TargetConeAE_And_TargetPBAE_Maintain_SinTower_Target_During_Interaction()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);

        // Copacabana console at [-312.5574, -416.0484, 417.75537]
        var consolePos = new System.Numerics.Vector3(-312.5574f, -416.0484f, 417.75537f);
        var console = entityMan.SpawnDeployable(291, consolePos, System.Numerics.Quaternion.Identity);
        shard.Entities[console.EntityId] = console;

        // Player standing 3.2m away in +Y direction, looking towards -Y (facing console)
        // Body facing console: 180 deg around Z
        var rotFacingConsole = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, MathF.PI);
        var playerPos = new System.Numerics.Vector3(-312.5574f, -416.0484f + 3.2f, 417.75537f);
        var character = entityMan.SpawnCharacter(356, playerPos, rotFacingConsole);
        character.SetControllingPlayer(player);
        character.SetInteractionTarget(console);
        shard.Entities[character.EntityId] = character;

        // Command 1154322: TargetConeAE (Range=3.5, Angle=90, IncludeInteractives=1)
        var coneDef = new GameServer.StaticDB.Records.apt.TargetConeAECommandDef
        {
            Id = 1154322,
            Range = 3.5f,
            Angle = 90f,
            IncludeInteractives = 1
        };
        var coneCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetConeAECommand(coneDef);
        var coneContext = new GameServer.Systems.Aptitude.Context(shard, character);
        var coneResult = default(GameServer.Systems.Aptitude.CommandResult);
        coneCmd.Execute(coneContext, ref coneResult);

        // Command 1154321: TargetPBAE (Radius=3.0, IncludeInteractives=1)
        var pbaeDef = new GameServer.StaticDB.Records.apt.TargetPBAECommandDef
        {
            Id = 1154321,
            Radius = 3.0f,
            IncludeInteractives = 1
        };
        var pbaeCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetPBAECommand(pbaeDef);
        var pbaeContext = new GameServer.Systems.Aptitude.Context(shard, character);
        var pbaeResult = default(GameServer.Systems.Aptitude.CommandResult);
        pbaeCmd.Execute(pbaeContext, ref pbaeResult);

        // At least one of the targeting commands MUST find the console so UpdateChain 1154324 does not abort!
        bool coneFound = coneContext.Targets.Contains(console);
        bool pbaeFound = pbaeContext.Targets.Contains(console);

        _output.WriteLine($"Cone found: {coneFound} (count={coneContext.Targets.Count}), PBAE found: {pbaeFound} (count={pbaeContext.Targets.Count})");
        Assert.True(coneFound || pbaeFound, "Player within 3.2m of console (InteractRadius=3.5) facing it must be matched by Cone or PBAE targeting!");
    }

    [Fact]
    public void Full_UpdateChain1154324_Maintains_Interaction_When_In_Range_And_Aborts_When_Walking_Away()
    {
        EnsureSDBLoaded();
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);

        // Copacabana console at [-312.5574, -416.0484, 417.75537]
        var consolePos = new System.Numerics.Vector3(-312.5574f, -416.0484f, 417.75537f);
        var console = entityMan.SpawnDeployable(291, consolePos, System.Numerics.Quaternion.Identity);
        shard.Entities[console.EntityId] = console;

        // Player standing 2.5m away in +Y direction, looking towards -Y (facing console)
        var rotFacingConsole = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, MathF.PI);
        var playerPos = new System.Numerics.Vector3(-312.5574f, -416.0484f + 2.5f, 417.75537f);
        var character = entityMan.SpawnCharacter(356, playerPos, rotFacingConsole);
        character.SetControllingPlayer(player);
        character.SetInteractionTarget(console);
        shard.Entities[character.EntityId] = character;

        // Setup interaction context simulating Effect 269 active
        var context = new GameServer.Systems.Aptitude.Context(shard, character);
        context.TargetStack.Push(new GameServer.Systems.Aptitude.AptitudeTargets(console));

        // Commands for Chain 1154324:
        var peekFormerDef = SDBInterface.GetPeekTargetsCommandDef(1154324) ?? new GameServer.StaticDB.Records.apt.PeekTargetsCommandDef { Id = 1154324, Former = 1, Current = 0 };
        var clearDef = SDBInterface.GetTargetClearCommandDef(1154323) ?? new GameServer.StaticDB.Records.apt.TargetClearCommandDef { Id = 1154323, Current = 1 };
        var coneDef = SDBInterface.GetTargetConeAECommandDef(1154322) ?? new GameServer.StaticDB.Records.apt.TargetConeAECommandDef { Id = 1154322, Range = 3.5f, Angle = 90f, IncludeInteractives = 1 };
        var pbaeDef = SDBInterface.GetTargetPBAECommandDef(1154321) ?? new GameServer.StaticDB.Records.apt.TargetPBAECommandDef { Id = 1154321, Radius = 3.0f, IncludeInteractives = 1 };
        var diffDef = SDBInterface.GetTargetDifferenceCommandDef(1154320) ?? new GameServer.StaticDB.Records.apt.TargetDifferenceCommandDef { Id = 1154320, ReplaceFormer = 1, SwapCurrentFormer = 1 };
        var hasTargetsSubDef = SDBInterface.GetHasTargetsDurationCommandDef(1154311) ?? new GameServer.StaticDB.Records.aptfs.HasTargetsDurationCommandDef { Id = 1154311, MinCount = 1, Negate = 0 };
        var clearSubDef = SDBInterface.GetTargetClearCommandDef(1154312) ?? new GameServer.StaticDB.Records.apt.TargetClearCommandDef { Id = 1154312, Current = 1 };
        var peekCurrentDef = SDBInterface.GetPeekTargetsCommandDef(1154313) ?? new GameServer.StaticDB.Records.apt.PeekTargetsCommandDef { Id = 1154313, Former = 0, Current = 1 };
        var finalDurationDef = SDBInterface.GetHasTargetsDurationCommandDef(1154318) ?? new GameServer.StaticDB.Records.aptfs.HasTargetsDurationCommandDef { Id = 1154318, MinCount = 1, Negate = 0 };

        var peekFormerCmd = new GameServer.Systems.Aptitude.Commands.Target.PeekTargetsCommand(peekFormerDef);
        var clearCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetClearCommand(clearDef);
        var coneCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetConeAECommand(coneDef);
        var pbaeCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetPBAECommand(pbaeDef);
        var diffCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetDifferenceCommand(diffDef);
        var hasTargetsSubCmd = new GameServer.Systems.Aptitude.Commands.Duration.HasTargetsDurationCommand(hasTargetsSubDef);
        var clearSubCmd = new GameServer.Systems.Aptitude.Commands.Target.TargetClearCommand(clearSubDef);
        var peekCurrentCmd = new GameServer.Systems.Aptitude.Commands.Target.PeekTargetsCommand(peekCurrentDef);
        var finalDurationCmd = new GameServer.Systems.Aptitude.Commands.Duration.HasTargetsDurationCommand(finalDurationDef);

        // Helper to run full sequence of Chain 1154324
        bool RunChain1154324(GameServer.Systems.Aptitude.Context ctx)
        {
            var res = default(GameServer.Systems.Aptitude.CommandResult);
            peekFormerCmd.Execute(ctx, ref res);
            clearCmd.Execute(ctx, ref res);
            coneCmd.Execute(ctx, ref res);
            pbaeCmd.Execute(ctx, ref res);
            diffCmd.Execute(ctx, ref res);

            // ConditionalBranch 1154319: If 1154311 (HasTargetsDuration), Then 1154312 (TargetClear), Else 1154313 (PeekTargets Current=1)
            var condRes = default(GameServer.Systems.Aptitude.CommandResult);
            hasTargetsSubCmd.Execute(ctx, ref condRes);
            if (condRes.Success)
            {
                // Target missing! Clear targets
                clearSubCmd.Execute(ctx, ref res);
            }
            else
            {
                // Target maintained! Peek target back
                peekCurrentCmd.Execute(ctx, ref res);
            }

            var finalRes = default(GameServer.Systems.Aptitude.CommandResult);
            finalDurationCmd.Execute(ctx, ref finalRes);
            return finalRes.Success;
        }

        // Scenario 1: Standing in front of console -> MUST PASS!
        bool maintained = RunChain1154324(context);
        Assert.True(maintained, "UpdateChain 1154324 must PASS when player is in front of console!");

        // Scenario 2: Player walks 15m away -> MUST FAIL (cleanly cancels interaction)
        character.SetPosition(new System.Numerics.Vector3(-312.5574f, -400.0f, 417.75537f));
        var contextAway = new GameServer.Systems.Aptitude.Context(shard, character);
        contextAway.TargetStack.Push(new GameServer.Systems.Aptitude.AptitudeTargets(console));
        bool abortedWhenFar = !RunChain1154324(contextAway);
        Assert.True(abortedWhenFar, "UpdateChain 1154324 must FAIL when player walks 15m away from console!");
    }

    [Fact]
    public void Waypoint181_Chunk4248_Resolves_To_Copacabana_SinTower_Console()
    {
        EnsureSDBLoaded();
        var wp = SDBInterface.GetMissionWaypoint(181);
        if (wp != null)
        {
            var worldPos = SDBInterface.GetMissionWaypointPosition(181, 448);
            var expectedPos = new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f);
            var dist = System.Numerics.Vector3.Distance(worldPos, expectedPos);
            _output.WriteLine($"Waypoint 181 World Position: ({worldPos.X}, {worldPos.Y}, {worldPos.Z}), dist to console: {dist:F2}m");
            Assert.True(dist < 1.0f, $"Waypoint 181 should resolve within 1m of Copacabana SIN tower console, but was {dist}m away");
        }
    }

    [Fact]
    public void NewCharacter_MapDiscovery_Initializes_Undiscovered_And_Unlocks_On_Interaction()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard) { PlayerId = 888 };
        var character = entityMan.SpawnCharacter(356, new System.Numerics.Vector3(-312.56f, -416.05f, 417.76f), System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Clients[(uint)player.PlayerId] = player;

        // New character starts with 0 unlocks (undiscovered map)
        Assert.Equal(0UL, character.ZoneUnlocks);
        Assert.Equal(0UL, character.RegionUnlocks);

        // Character_BaseController starts with 0
        Assert.Equal(0UL, character.Character_BaseController.ZoneUnlocksProp);
        Assert.Equal(0UL, character.Character_BaseController.RegionUnlocksProp);

        // Complete interaction with Copacabana SIN tower (deployable 291)
        var sinTower = entityMan.SpawnDeployable(291, character.Position, System.Numerics.Quaternion.Identity);
        character.SetInteractionTarget(sinTower);
        GameServer.Systems.Aptitude.Commands.Interaction.EndInteractionCommand.CompleteInteraction(shard, character, sinTower, 100);

        // Sector 0 (Copacabana) is now unlocked on character and controller
        Assert.Equal(1UL, character.ZoneUnlocks & 1UL);
        Assert.Equal(1UL, character.Character_BaseController.ZoneUnlocksProp & 1UL);
    }

    [Fact]
    public void SinTower_Full_Interaction_Timeline_Maintains_Effects_And_Completes_At_100_Percent()
    {
        EnsureSDBLoaded();
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var abilitySystem = new GameServer.Systems.Aptitude.AbilitySystem(shard);
        shard.Abilities = abilitySystem;
        shard.ZoneId = 448;
        var missionService = new GameServer.Systems.Missions.MissionService(shard, shard.EventBus);
        shard.Missions = missionService;

        var consolePos = new System.Numerics.Vector3(-312.5574f, -416.0484f, 417.75537f);
        var sinTower = entityMan.SpawnDeployable(291, consolePos, System.Numerics.Quaternion.Identity);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard) { PlayerId = 777 };
        var character = entityMan.SpawnCharacter(356, consolePos + new System.Numerics.Vector3(0, 2, 0), System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, MathF.PI));
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Clients[(uint)player.PlayerId] = player;
        shard.Entities[character.EntityId] = character;
        shard.Entities[sinTower.EntityId] = sinTower;

        // Initialize Missions (including 469 and 636)
        missionService.InitializePlayerMissions(player);

        // Map starts unexplored (0)
        Assert.Equal(0UL, character.ZoneUnlocks & 1UL);

        // Activate Ability 187 (Press 'E')
        abilitySystem.HandleActivateAbility(shard, character, 187, shard.CurrentTime, new GameServer.Systems.Aptitude.AptitudeTargets(sinTower));

        // Interaction should be initiated
        Assert.NotNull(character.InteractionTarget);
        Assert.Same(sinTower, character.InteractionTarget);

        // Effects 269 and 2211 must be active
        Assert.Contains(character.GetActiveEffects(), e => e != null && e.Effect.Id == 269);
        Assert.Contains(character.GetActiveEffects(), e => e != null && e.Effect.Id == 2211);

        // Simulate 2000ms duration with server ticks every 200ms
        for (int elapsed = 200; elapsed < 2000; elapsed += 200)
        {
            shard.CurrentTimeLong += 200;
            abilitySystem.ProcessTarget(character, shard.CurrentTime);

            // Both effects MUST stay active throughout the entire hold!
            Assert.True(character.GetActiveEffects().Any(e => e != null && e.Effect.Id == 269),
                $"Effect 269 (interaction channel) must remain active at elapsed={elapsed}ms");
            Assert.True(character.GetActiveEffects().Any(e => e != null && e.Effect.Id == 2211),
                $"Effect 2211 (interaction hold timer) must remain active at elapsed={elapsed}ms");
            Assert.NotNull(character.InteractionTarget);
        }

        // At 2000ms, interaction completes at 100%
        shard.CurrentTimeLong += 200;
        GameServer.Systems.Aptitude.Commands.Interaction.EndInteractionCommand.CompleteInteraction(shard, character, sinTower, 100);

        // Sector 0 (Copacabana) is now unlocked on character and network controller
        Assert.Equal(1UL, character.ZoneUnlocks & 1UL);
        Assert.Equal(1UL, character.Character_BaseController.ZoneUnlocksProp & 1UL);

        // Interaction state is cleared
        Assert.Null(character.InteractionTarget);
        Assert.Equal(0u, character.Emote.Id);

        // Verify sequenced messages include interaction packets
        Assert.NotEmpty(player.SequencedMessages);
    }

    [Fact]
    public void CombatController_DeactivateAbility_Ignored_During_Channeled_Interaction()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var abilitySystem = new GameServer.Systems.Aptitude.AbilitySystem(shard);
        shard.Abilities = abilitySystem;

        var consolePos = new System.Numerics.Vector3(-312.5574f, -416.0484f, 417.75537f);
        var sinTower = entityMan.SpawnDeployable(291, consolePos, System.Numerics.Quaternion.Identity);
        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, consolePos + new System.Numerics.Vector3(0, 2, 0), System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;
        shard.Entities[sinTower.EntityId] = sinTower;

        // Start channeled interaction (e.g. SIN tower with 2000ms duration)
        character.SetInteractionTarget(sinTower);
        character.InteractionStartTime = shard.CurrentTime;
        character.InteractionTimer = new System.Threading.Timer(_ => { }, null, 2000, System.Threading.Timeout.Infinite);

        var combatController = new CombatController();
        combatController.Init(player, player, shard, Serilog.Log.Logger);

        // Player releases 'E' key -> client sends DeactivateAbility (Slot 4)
        var deactivateMsg = new AeroMessages.GSS.Character.Command.DeactivateAbility
        {
            AbilitySlotIndex = 4
        };
        combatController.DeactivateAbility(player, player, character.EntityId, PackAero(deactivateMsg));

        // Channeled interaction target and timer must NOT be cancelled on key release!
        Assert.NotNull(character.InteractionTarget);
        Assert.Same(sinTower, character.InteractionTarget);
        Assert.NotNull(character.InteractionTimer);

        character.CancelInteractionTimer();
    }

    [Fact]
    public void RequireHasEffectCommand_Evaluates_Bearer_In_DurationChain()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        var abilitySystem = new GameServer.Systems.Aptitude.AbilitySystem(shard);
        shard.Abilities = abilitySystem;

        var player = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var character = entityMan.SpawnCharacter(356, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity);
        character.SetControllingPlayer(player);
        var deployable = entityMan.SpawnDeployable(291, new System.Numerics.Vector3(2, 0, 0), System.Numerics.Quaternion.Identity);

        // Command 1135856: RequireHasEffect (EffectId=269, Negate=0)
        var def = new GameServer.StaticDB.Records.aptfs.RequireHasEffectCommandDef
        {
            Id = 1135856,
            EffectId = 269,
            Negate = 0,
            StackCount = 1
        };
        var cmd = new GameServer.Systems.Aptitude.Commands.Requirement.RequireHasEffectCommand(def);

        // Context representing DurationEffect ticking on character (Self) with deployable as Target
        var ctx = new GameServer.Systems.Aptitude.Context(shard, character)
        {
            ExecutionHint = GameServer.Systems.Aptitude.ExecutionHint.DurationEffect,
            Self = character,
            Targets = new GameServer.Systems.Aptitude.AptitudeTargets(deployable)
        };

        // Case 1: Character does NOT have Effect 269 -> Command must FAIL
        var res1 = default(GameServer.Systems.Aptitude.CommandResult);
        cmd.Execute(ctx, ref res1);
        Assert.False(res1.Success);

        // Case 2: Character HAS Effect 269 -> Command must PASS even though Target (deployable) does not have it!
        var eff269 = abilitySystem.Factory.LoadEffect(269);
        character.AddEffect(eff269, new GameServer.Systems.Aptitude.Context(shard, character));

        var res2 = default(GameServer.Systems.Aptitude.CommandResult);
        cmd.Execute(ctx, ref res2);
        Assert.True(res2.Success, "RequireHasEffectCommand in DurationEffect hint must evaluate Self (bearer) and PASS when bearer has Effect 269!");
    }

    private static GamePacket PackAero<T>(T aeroObj)
        where T : IAero
    {
        var bytes = new byte[aeroObj.GetPackedSize()];
        aeroObj.Pack(bytes);
        return new GamePacket(default, bytes);
    }

    [Fact]
    public void SinTower_Interaction_Unlocks_Region_FogOfWar_Bitmask()
    {
        EnsureSDBLoaded();
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { PlayerId = 1001 };
        var character = new CharacterEntity(shard, 1001);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.EntityMan.Add(character.EntityId, character);

        var endInteractionCmd = new EndInteractionCommand(100);
        var sinDeployable = new DeployableEntity(shard, 0x9999, 291, 0); // Copacabana SIN tower console
        shard.EntityMan.Add(sinDeployable.EntityId, sinDeployable);
        character.SetInteractionTarget(sinDeployable);

        var ctx = new GameServer.Systems.Aptitude.Context(shard, character)
        {
            Targets = new GameServer.Systems.Aptitude.AptitudeTargets(sinDeployable),
            Initiator = character,
            Self = character
        };

        const ulong CoralForestRegionMask = 0x7FFF_FFFF_FFFFUL;
        var res = default(GameServer.Systems.Aptitude.CommandResult);
        endInteractionCmd.Execute(ctx, ref res);

        Assert.Equal(1UL, character.Character_BaseController.ZoneUnlocksProp & 1UL);
        Assert.Equal(CoralForestRegionMask, character.Character_BaseController.RegionUnlocksProp & CoralForestRegionMask);
    }

    [Fact]
    public void Verides_ShutterDoor_Deployable_Structure_And_OpenNearbyShutterDoors()
    {
        EnsureSDBLoaded();
        var shard = new FakeShard();

        var door = new DeployableEntity(shard, 0x45001, 3014, 0);
        door.SetPosition(new System.Numerics.Vector3(-193.39f, -274.73f, 462.47f));
        shard.EntityMan.Add(door.EntityId, door);

        Assert.True(shard.Entities.ContainsKey(door.EntityId));

        // Open door within 15m radius of terminal
        var terminalPos = new System.Numerics.Vector3(-190.78f, -274.74f, 462.62f);
        DeployableEntity.OpenNearbyShutterDoors(shard, terminalPos, 15.0f);

        Assert.False(shard.Entities.ContainsKey(door.EntityId), "Deployable 3014 shutter door must be removed from shard when OpenNearbyShutterDoors is called!");
    }

    [Fact]
    public void Mission425_NonProximityObjective_DisqualifiesProximityWaypoint()
    {
        Assert.False(GameServer.Systems.Missions.MissionService.IsNonProximityObjective("Proceed to the Battleframe Garage", "Proceed to the Battleframe Garage"));
        Assert.True(GameServer.Systems.Missions.MissionService.IsNonProximityObjective("Unlock Secondary Weapon Slot", "Unlock your secondary weapon slot in the Garage."));
        Assert.True(GameServer.Systems.Missions.MissionService.IsNonProximityObjective("Equip Your New Secondary Weapon", "Equip the new secondary weapon you purchased."));
    }

    [Fact]
    public void AllSinTowerDeployableTypes_CompleteInteraction_GrantsMapUnlocks()
    {
        uint[] sinTowerTypes =
        [
            291, 152, 360, 367, 405, 406, 407, 408, 409, 410,
            411, 412, 413, 414, 455, 535, 536, 558, 571, 775,
            776, 1023, 108, 1271, 1344, 1349, 1375, 1563, 1652,
            1771, 1772, 1773, 1774, 1775, 2145, 2254, 2425, 2742,
            3200, 3201, 3215, 3578, 3689, 3757
        ];

        Assert.True(sinTowerTypes.Length >= 23, "Must cover at least 23 authentic SIN tower/uplink deployables");

        EnsureSDBLoaded();
        foreach (var defId in sinTowerTypes)
        {
            var shard = new PIN.Tests.TestHelpers.FakeShard();
            var player = new PIN.Tests.TestHelpers.TestPlayer(shard) { PlayerId = 1001 };
            var character = new CharacterEntity(shard, 1001);
            character.SetControllingPlayer(player);
            player.CharacterEntity = character;
            shard.EntityMan.Add(character.EntityId, character);

            var tower = new DeployableEntity(shard, 0x9999, defId, 0);
            shard.EntityMan.Add(tower.EntityId, tower);
            character.SetInteractionTarget(tower);

            EndInteractionCommand.CompleteInteraction(shard, character, tower, 100);

            Assert.NotNull(character.Character_BaseController);
            Assert.Equal(0xFFFF_FFFF_FFFF_FFFFUL, character.Character_BaseController.ZoneUnlocksProp);
            Assert.Equal(0xFFFF_FFFF_FFFF_FFFFUL, character.Character_BaseController.RegionUnlocksProp);
        }
    }
}

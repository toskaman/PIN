using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.Data;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9: PIN's CharacterLoadout stats for the retail loadouts vs the CharacterStats the retail server sent
/// (character_stats.json). Output: research/captures/2016-11-15/CHARACTER_STATS_REPLAY.md
/// </summary>
[Collection("StaticDB")]
public class CharacterStatsReplayTests
{
    public static (int Match, int Total, string Report) Compare()
    {
        if (!File.Exists(CaptureCharacterStatsTests.JsonPath) || !File.Exists(CaptureLoadoutTests.JsonPath))
        {
            return (0, 0, string.Empty);
        }

        _ = AuditSdb.Raw;
        var names = AuditSdb.Load<AttributeDefinition>("dbitems::AttributeDefinition").ToDictionary(a => (ushort)a.Id, a => (a.Name ?? string.Empty).Trim());
        var snaps = System.Text.Json.JsonSerializer.Deserialize<List<CaptureCharacterStatsTests.Snapshot>>(File.ReadAllText(CaptureCharacterStatsTests.JsonPath)) ?? [];
        var loadouts = System.Text.Json.JsonSerializer.Deserialize<List<CaptureLoadoutTests.RetailLoadout>>(File.ReadAllText(CaptureLoadoutTests.JsonPath)) ?? [];
        var sb = new StringBuilder();
        int match = 0, total = 0;
        foreach (var s in snaps.Where(x => x.WeaponA.Count > 0))
        {
            var rl = loadouts.FirstOrDefault(l => l.Id == s.Loadout);
            if (rl == null)
            {
                continue;
            }

            var refData = new LoadoutReferenceData { LoadoutId = rl.Id, ChassisId = rl.Chassis };
            foreach (var (slot, item) in rl.Items.Where(kv => kv.Value != 0))
            {
                refData.SlottedItemsPvE[(LoadoutSlotType)slot] = item;
                if (rl.Modules.TryGetValue(slot, out var mods))
                {
                    refData.SlotModulesPvE[(LoadoutSlotType)slot] = mods.ToArray();
                }
            }

            refData.PerksPvE = rl.Perks.ToArray();
            var lo = new CharacterLoadout(refData);
            // retail: "Level 45 / 40, EffectiveLevel 30" (pass 10: level sync of the Power-Rating attributes)
            var lm = System.Text.RegularExpressions.Regex.Match(s.Levels, @"Level (\d+), EffectiveLevel (\d+)");
            lo.SetLevels(lm.Success ? int.Parse(lm.Groups[1].Value) : 30, lm.Success ? int.Parse(lm.Groups[2].Value) : 30);

            // Power-Rating attributes (a source row with module_max < -1) that still differ are listed apart
            var sources = rl.Items.Values.Append(rl.Chassis).Concat(rl.Perks).Where(i => i != 0).ToList();
            bool LevelScaled(ushort id) => sources.Any(i => GameServer.StaticDB.SDBInterface.GetItemAttributeRange(i).TryGetValue(id, out var r) && r.ModuleMax < -1);
            Dictionary<ushort, float> P(AeroMessages.GSS.StatsData[] a) => a.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Last().Value);
            sb.Append($"## Loadout {rl.Id} '{rl.Name}'\n\n| Group | Attribute | Retail | PIN | Verdict |\n|---|---|---|---|---|\n");
            foreach (var (group, retail, pin) in new[]
            {
                ("item", s.Items, P(lo.GetItemAttributes())),
                ("weapon A", s.WeaponA, P(lo.GetPrimaryWeaponAttributes())),
                ("weapon B", s.WeaponB, P(lo.GetSecondaryWeaponAttributes())),
                ("categories 1", s.Categories1, P(lo.GetItemModuleScalars())),
                ("categories 2", s.Categories2, P(lo.GetItemCharacterScalars())),
            })
            {
                foreach (var id in retail.Keys.Union(pin.Keys).OrderBy(k => k))
                {
                    bool hasR = retail.TryGetValue(id, out var r);
                    bool hasP = pin.TryGetValue(id, out var p);
                    bool ok = hasR && hasP && Math.Abs(r - p) <= Math.Max(0.01, Math.Abs(r) * 0.005);
                    bool scaled = !ok && group is "item" or "weapon A" or "weapon B" && LevelScaled(id);
                    if (!scaled)
                    {
                        total++;
                        match += ok ? 1 : 0;
                    }

                    sb.Append($"| {group} | {id} {names.GetValueOrDefault(id)} | {(hasR ? r.ToString("0.###") : "—")} | {(hasP ? p.ToString("0.###") : "—")} | {(ok ? "ok" : scaled ? $"level-scaled ×{(p != 0 ? r / p : 0):0.#####}" : hasR && hasP ? $"×{(r != 0 ? p / r : 0):0.###}" : "missing")} |\n");
                }
            }

            sb.Append('\n');
        }

        return (match, total, sb.ToString());
    }

    [Fact]
    public void Compare_Retail_Character_Stats()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var (match, total, report) = Compare();
        if (total == 0)
        {
            return;
        }

        File.WriteAllText(Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "CHARACTER_STATS_REPLAY.md"),
            $"# Retail CharacterStats vs PIN CharacterLoadout (generated)\n\nGenerated by `CharacterStatsReplayTests`: {match} of {total} values agree (±0.5 %); \"level-scaled\" rows (Power-Rating attributes that still differ after PIN's level sync) are not counted.\n\n" + report);
    }
}

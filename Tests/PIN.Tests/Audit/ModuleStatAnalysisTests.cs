using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9 research aid: for every retail CharacterStats value, the items that contribute the attribute (base,
/// module_max, per_level, module_effect), the attribute's category and its effectiveness, and the category scalars of
/// the item and of its instance modules. Output: research/captures/2016-11-15/MODULE_STAT_ANALYSIS.md
/// </summary>
[Collection("StaticDB")]
public class ModuleStatAnalysisTests
{
    [Fact]
    public void Analyse_Module_Stats()
    {
        if (!AuditSdb.Available || !File.Exists(CaptureCharacterStatsTests.JsonPath) || !File.Exists(CaptureLoadoutTests.JsonPath))
        {
            return;
        }

        _ = AuditSdb.Raw;
        var defs = AuditSdb.Load<AttributeDefinition>("dbitems::AttributeDefinition").ToDictionary(a => (ushort)a.Id);
        var snaps = System.Text.Json.JsonSerializer.Deserialize<List<CaptureCharacterStatsTests.Snapshot>>(File.ReadAllText(CaptureCharacterStatsTests.JsonPath)) ?? [];
        var loadouts = System.Text.Json.JsonSerializer.Deserialize<List<CaptureLoadoutTests.RetailLoadout>>(File.ReadAllText(CaptureLoadoutTests.JsonPath)) ?? [];
        string Scal(uint item) => string.Join(" ", SDBInterface.GetItemModuleScalars(item).Select(k => $"m{k.Key}={k.Value.Item1:0.##}/{k.Value.Item2:0.##}")
            .Concat(SDBInterface.GetItemCharacterScalars(item).Select(k => $"c{k.Key}={k.Value.Item1:0.##}/{k.Value.Item2:0.##}")));
        var sb = new StringBuilder("# Module / level stat analysis (generated)\n\n`ratio` = retail / Σ base. Item scalars: m = ItemModuleScalars, c = ItemCharacterScalars (value/per_level).\n\n");
        foreach (var s in snaps.Where(x => x.WeaponA.Count > 0))
        {
            var rl = loadouts.FirstOrDefault(l => l.Id == s.Loadout);
            if (rl == null)
            {
                continue;
            }

            sb.Append($"## Loadout {rl.Id} '{rl.Name}' ({s.Levels})\n\n");
            foreach (var (slot, item) in rl.Items.OrderBy(k => k.Key))
            {
                var mods = rl.Modules.GetValueOrDefault(slot) ?? [];
                sb.Append($"- slot {slot} item {item} '{AuditSdb.ItemName(item)}' lvl {SDBInterface.GetRootItem(item)?.Level} [{Scal(item)}]; modules: {string.Join("; ", mods.Where(m => m != 0).Select(m => $"{m} '{AuditSdb.ItemName(m)}' [{Scal(m)}]"))}\n");
            }

            sb.Append($"- chassis {rl.Chassis} [{Scal(rl.Chassis)}]\n\n| Group | Attribute | Cat (eff, scalar) | Retail | Σ base | ratio | ratio/0.59539 | Sources (item: base, max, per_level, effect) |\n|---|---|---|---|---|---|---|---|\n");
            var sources = rl.Items.Values.Append(rl.Chassis).Where(i => i != 0).Distinct().ToList();
            foreach (var (group, retail, only) in new[] { ("item", s.Items, (uint?)null), ("weapon A", s.WeaponA, rl.Items.GetValueOrDefault(1)), ("weapon B", s.WeaponB, rl.Items.GetValueOrDefault(2)) })
            {
                foreach (var (id, r) in retail.OrderBy(k => k.Key))
                {
                    var rows = (only is { } o ? new List<uint> { o } : sources).Select(i => (Item: i, R: SDBInterface.GetItemAttributeRange(i).GetValueOrDefault(id))).Where(x => x.R != null).ToList();
                    float sum = rows.Sum(x => x.R!.Base);
                    var def = defs.GetValueOrDefault(id);
                    var cat = def == null ? null : SDBInterface.GetAttributeCategory(def.AttributeCategory);
                    string ratio = sum != 0 ? (r / sum).ToString("0.#####") : "—";
                    string ratio2 = sum != 0 ? (r / sum / 0.59539f).ToString("0.#####") : "—";
                    sb.Append($"| {group} | {id} {def?.Name?.Trim()} | {def?.AttributeCategory} ({cat?.ModuleEffectiveness:0.###}, {cat?.IsScalar}){(def?.Inverse == 1 ? " inv" : string.Empty)} | {r:0.####} | {sum:0.####} | {ratio} | {ratio2} | {string.Join("; ", rows.Select(x => $"{x.Item}: {x.R!.Base:0.###}, {x.R.ModuleMax:0.###}, {x.R.PerLevel:0.###}, {x.R.ModuleEffect:0.###}"))} |\n");
                }
            }

            sb.Append('\n');
        }

        File.WriteAllText(Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "MODULE_STAT_ANALYSIS.md"), sb.ToString());
    }
}

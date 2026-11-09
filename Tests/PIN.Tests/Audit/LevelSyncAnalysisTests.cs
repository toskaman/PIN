using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 10 research aid: the Power-Rating AttributeRange rows (module_max below -1) grouped by item level, and the
/// LevelCategoryScalars table. Output: _scratch/audit/_level_sync.txt
/// </summary>
[Collection("StaticDB")]
public class LevelSyncAnalysisTests
{
    [Fact]
    public void Dump_PowerRating_Curve()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var root = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir)!)!;
        var ranges = (Dictionary<KeyValuePair<uint, ushort>, AttributeRange>)typeof(SDBInterface).GetField("_attributeRange", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        var scalars = (Dictionary<KeyValuePair<uint, uint>, LevelCategoryScalars>)typeof(SDBInterface).GetField("_levelCategoryScalars", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        var sb = new StringBuilder("# Power-Rating curve (generated)\n\n## item level -> distinct -module_max (count)\n\n");
        var byLevel = new SortedDictionary<int, Dictionary<float, int>>();
        var ratio = new SortedDictionary<int, List<float>>();
        foreach (var r in ranges.Values.Where(r => r.ModuleMax < -1))
        {
            var ri = SDBInterface.GetRootItem(r.ItemId);
            if (ri == null)
            {
                continue;
            }

            if (!byLevel.TryGetValue(ri.Level, out var d))
            {
                byLevel[ri.Level] = d = new Dictionary<float, int>();
            }

            d[-r.ModuleMax] = d.GetValueOrDefault(-r.ModuleMax) + 1;
        }

        foreach (var (lvl, d) in byLevel)
        {
            sb.Append($"- {lvl}: {string.Join(", ", d.OrderByDescending(x => x.Value).Take(8).Select(x => $"{x.Key:0.#####} ({x.Value})"))}\n");
        }

        sb.Append("\n## per attribute: level -> distinct -module_max\n\n");
        int single = 0, multi = 0;
        foreach (var g in ranges.Values.Where(r => r.ModuleMax < -1).GroupBy(r => r.AttributeId).OrderBy(g => g.Key))
        {
            var lv = g.Select(r => (L: (int)(SDBInterface.GetRootItem(r.ItemId)?.Level ?? 0), M: -r.ModuleMax)).Where(x => x.L > 0).GroupBy(x => x.L).OrderBy(x => x.Key).ToList();
            bool isSingle = lv.All(x => x.Select(y => y.M).Distinct().Count() == 1);
            single += isSingle ? 1 : 0;
            multi += isSingle ? 0 : 1;
            sb.Append($"- {g.Key} {SDBInterface.GetAttributeDefinition(g.Key)?.Name?.Trim()} ({(isSingle ? "single" : "MULTI")}): {string.Join(" ", lv.Select(x => $"{x.Key}={string.Join("/", x.Select(y => y.M).Distinct().Select(m => m.ToString("0.###")))}"))}\n");
        }

        sb.Append($"\nsingle-curve attributes: {single}, multi: {multi}\n");
        sb.Append("\n## LevelCategoryScalars (category: level=scalar)\n\n");
        foreach (var g in scalars.Values.GroupBy(s => s.AttributeCategory).OrderBy(g => g.Key))
        {
            sb.Append($"- {g.Key}: {string.Join(" ", g.OrderBy(s => s.Level).Select(s => $"{s.Level}={s.Scalar:0.####}"))}\n");
        }

        Directory.CreateDirectory(Path.Combine(root, "_scratch", "audit"));
        File.WriteAllText(Path.Combine(root, "_scratch", "audit", "_level_sync.txt"), sb.ToString());
    }
}

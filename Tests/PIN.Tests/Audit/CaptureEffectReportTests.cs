using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB.Records.apt;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>AUDIT: names and lifetime statistics of the status effects seen in the retail 2016-11-15 capture.</summary>
[Collection("StaticDB")]
public class CaptureEffectReportTests
{
    [Fact]
    public void Report_Status_Effect_Lifetimes()
    {
        var dir = CaptureDecodeTests.OutDir("2016-11-15");
        var tsv = Path.Combine(dir, "status_effects.tsv");
        if (!AuditSdb.Available || !File.Exists(tsv))
        {
            return;
        }

        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        var tags = AuditSdb.Load<StatusEffectTags>("apt::StatusEffectTags").GroupBy(t => t.StatusfxId).ToDictionary(g => g.Key, g => string.Join(",", g.Select(t => t.TagtypeId)));
        var rows = File.ReadAllLines(tsv)
            .Where(l => l.Length > 0 && char.IsDigit(l[0]))
            .Select(l => l.Split('\t'))
            .Select(p => (Effect: uint.Parse(p[0]), View: p[1], Ms: double.Parse(p[4].Replace(',', '.'), CultureInfo.InvariantCulture)))
            .ToList();

        var sb = new StringBuilder("# Status effect lifetimes in the retail capture (2016-11-15, protocol of client 1962)\n\n");
        sb.Append("Observed from CombatController (the recording player, \"self\") and CombatView (other characters) status-effect slots. ");
        sb.Append("Lifetimes shorter than the capture resolution or cut by scope-out are included as observed.\n\n");
        sb.Append("| Effect | Name | Tags | Duration chain | View | Count | Min ms | Median ms | Max ms |\n|---|---|---|---|---|---|---|---|---|\n");
        foreach (var g in rows.GroupBy(r => (r.Effect, r.View)).OrderBy(g => g.Key.View).ThenByDescending(g => g.Count()))
        {
            var ms = g.Select(r => r.Ms).OrderBy(x => x).ToList();
            var se = effects.GetValueOrDefault(g.Key.Effect);
            sb.Append($"| {g.Key.Effect} | {AuditSdb.Text(se?.NameId ?? 0).Replace('|', '/')} | {tags.GetValueOrDefault(g.Key.Effect, "-")} | {(se?.DurationChain != 0 ? "yes" : "no")} | {g.Key.View} | {ms.Count} | {ms[0]:F0} | {ms[ms.Count / 2]:F0} | {ms[^1]:F0} |\n");
        }

        File.WriteAllText(Path.Combine(dir, "STATUS_EFFECTS.md"), sb.ToString());
    }
}

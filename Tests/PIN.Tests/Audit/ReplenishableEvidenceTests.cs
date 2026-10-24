using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB.Records.apt;
using Xunit;
using CommandType = GameServer.Systems.Aptitude.CommandType;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9: retail lifetimes of the effects whose DURATION chain is ReplenishableDuration (from STATUS_EFFECTS.md),
/// with what else the duration chain holds, to calibrate the window of an effect that is never replenished.
/// Output: research/captures/2016-11-15/REPLENISHABLE.md
/// </summary>
[Collection("StaticDB")]
public class ReplenishableEvidenceTests
{
    [Fact]
    public void Replenishable_Lifetimes()
    {
        var table = Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "STATUS_EFFECTS.md");
        if (!AuditSdb.Available || !File.Exists(table))
        {
            return;
        }

        var rows = File.ReadAllLines(table).Where(l => l.StartsWith("| ") && char.IsDigit(l[2])).Select(l => l.Split('|').Select(x => x.Trim()).ToArray()).ToList();
        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        var walker = new AptitudeGraphWalker();
        var sb = new StringBuilder("# Retail lifetimes of ReplenishableDuration effects (generated)\n\n| Effect | View | Count | Min ms | Median ms | Max ms | Duration chain | Replenished by |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var r in rows)
        {
            if (!uint.TryParse(r[1], out var id) || !effects.TryGetValue(id, out var se) || se.DurationChain == 0)
            {
                continue;
            }

            var dur = walker.LoadChainCommands(se.DurationChain);
            if (!dur.Any(c => (CommandType)c.Subtype == CommandType.ReplenishableDuration))
            {
                continue;
            }

            sb.Append($"| {id} | {r[5]} | {r[6]} | {r[7]} | {r[8]} | {r[9]} | {string.Join(" ; ", dur.Select(c => ChainContextDumpTests.Describe(c.Cmd, c.Subtype)))} | |\n");
        }

        File.WriteAllText(Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "REPLENISHABLE.md"), sb.ToString());

        // fixed TimeDuration effects: observed lifetime vs DurationMs and the DURATION tick (UpdateFrequency)
        var tb = new StringBuilder("# Retail lifetimes of fixed TimeDuration effects (generated)\n\nObserved lifetime vs the TimeDuration of the effect's DURATION chain and its tick (UpdateFrequency).\n\n| Effect | View | Count | Min ms | Median ms | Max ms | DurationMs | Tick ms | Median / Duration |\n|---|---|---|---|---|---|---|---|---|\n");
        foreach (var r in rows)
        {
            if (!uint.TryParse(r[1], out var id) || !effects.TryGetValue(id, out var se) || se.DurationChain == 0)
            {
                continue;
            }

            var dur = walker.LoadChainCommands(se.DurationChain);
            var td = dur.Select(c => c.Cmd == null ? null : AptitudeGraphWalker.GetDef(c.Cmd) as GameServer.StaticDB.Records.apt.TimeDurationCommandDef).FirstOrDefault(d => d != null);
            if (td == null || td.DurationMs == 0 || td.DurationRegop != 0 || td.Negate != 0 || dur.Any(c => (CommandType)c.Subtype is CommandType.LoadRegisterFromItemStat or CommandType.ReplenishableDuration))
            {
                continue;
            }

            double med = double.Parse(r[8]);
            tb.Append($"| {id} | {r[5]} | {r[6]} | {r[7]} | {r[8]} | {r[9]} | {td.DurationMs} | {se.UpdateFrequency} | {med / td.DurationMs:0.00} |\n");
        }

        File.WriteAllText(Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "TIME_DURATION.md"), tb.ToString());
    }
}

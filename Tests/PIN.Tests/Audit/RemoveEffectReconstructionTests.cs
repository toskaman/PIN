using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameServer.StaticDB.Records.apt;
using GameServer.Systems.Aptitude;
using CommandType = GameServer.Systems.Aptitude.CommandType;
using Xunit;

#nullable enable

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: evidence for the server-only ImpactRemoveEffect.EffectId (3 791 of 3 812 commands have none in the aptgss
/// dump; 21 were filled in by the community from captures). Hypotheses from the chain context are measured against those
/// 21 before being used. Output: research/audit/REMOVE_EFFECT.md.
/// </summary>
[Collection("StaticDB")]
public class RemoveEffectReconstructionTests
{
    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint EffectId { get; set; }
        public bool RemoveFromSelf { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    [Fact]
    public void Analyse_ImpactRemoveEffect()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        var abilities = AuditSdb.SdbDict<AbilityData>("_abilityData");

        // chain -> owning effect and role
        var owner = new Dictionary<uint, (uint Effect, string Role)>();
        foreach (var se in effects.Values)
        {
            foreach (var (ch, role) in new[] { (se.ApplyChain, "APPLY"), (se.DurationChain, "DURATION"), (se.UpdateChain, "UPDATE"), (se.RemoveChain, "REMOVE") })
            {
                if (ch != 0)
                {
                    owner.TryAdd(ch, (se.Id, role));
                }
            }
        }

        // all chains reachable from abilities and effects
        var chains = new HashSet<uint>(owner.Keys);
        foreach (var ad in abilities.Values)
        {
            chains.UnionWith(walker.WalkAbility(ad.Id, false, false).Chains);
        }

        foreach (var se in effects.Values)
        {
            chains.UnionWith(walker.WalkEffect(se.Id).Chains);
        }

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        var known = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "aptgss_agsImpactRemoveEffectCommandDef.json"))).RootElement
            .EnumerateArray().Where(e => e.TryGetProperty("effect_id", out _)).ToDictionary(e => e.GetProperty("id").GetUInt32(), e => e.GetProperty("effect_id").GetUInt32());

        // hypotheses per command
        var hyp = new Dictionary<uint, Dictionary<string, uint>>();
        var where = new Dictionary<uint, string>();
        foreach (var ch in chains)
        {
            var cmds = walker.LoadChainCommands(ch);
            for (int i = 0; i < cmds.Count; i++)
            {
                if ((CommandType)cmds[i].Subtype != CommandType.ImpactRemoveEffect)
                {
                    continue;
                }

                uint id = cmds[i].CmdId;
                if (!hyp.TryGetValue(id, out var h))
                {
                    hyp[id] = h = new Dictionary<string, uint>();
                }

                where.TryAdd(id, owner.TryGetValue(ch, out var o) ? $"effect {o.Effect} {o.Role}" : $"chain {ch}");
                if (owner.TryGetValue(ch, out o))
                {
                    h.TryAdd($"self-{o.Role}", o.Effect);
                }

                if (i + 1 < cmds.Count && cmds[i + 1].Cmd != null && AptitudeGraphWalker.GetDef(cmds[i + 1].Cmd!) is { } nd && EffectOf(nd) is uint ne && ne != 0)
                {
                    h.TryAdd($"next-{((CommandType)cmds[i + 1].Subtype)}", ne);
                }

                for (int j = i - 1; j >= 0; j--)
                {
                    if (cmds[j].Cmd != null && AptitudeGraphWalker.GetDef(cmds[j].Cmd!) is { } pd && EffectOf(pd) is uint pe && pe != 0)
                    {
                        h.TryAdd($"prev-{((CommandType)cmds[j].Subtype)}", pe);
                        break;
                    }
                }
            }
        }

        var sb = new StringBuilder("# ImpactRemoveEffect evidence (generated)\n\n");
        sb.Append($"{hyp.Count} ImpactRemoveEffect commands reachable; {known.Count} with a community effect id.\n\n## Hypotheses measured on the known commands\n\n| hypothesis | applicable | correct |\n|---|---|---|\n");
        var keys = hyp.Values.SelectMany(h => h.Keys).Distinct().OrderBy(k => k);
        foreach (var k in keys)
        {
            var app = known.Where(kv => hyp.TryGetValue(kv.Key, out var h) && h.ContainsKey(k)).ToList();
            sb.Append($"| {k} | {app.Count} | {app.Count(kv => hyp[kv.Key][k] == kv.Value)} |\n");
        }

        sb.Append("\n## Known commands\n\n");
        foreach (var (id, eff) in known.OrderBy(k => k.Key))
        {
            sb.Append($"- {id} → {eff} ({where.GetValueOrDefault(id, "unreached")}): {string.Join(", ", hyp.GetValueOrDefault(id)?.Select(kv => $"{kv.Key}={kv.Value}") ?? [])}\n");
        }

        // Capture evidence: status effect slots of the 2016-11-15 capture. For a command owned by effect X (APPLY or
        // REMOVE chain), the effects that disappear from the same entity within 150 ms of X appearing/disappearing are
        // candidates; a candidate seen every time X did that is the command's target.
        var capFile = Path.Combine(repoRoot, "research", "captures", "2016-11-15", "status_effects.tsv");
        var capture = new List<(uint Effect, string Entity, double Start, double End)>();
        if (File.Exists(capFile))
        {
            foreach (var line in File.ReadLines(capFile).Where(l => !l.StartsWith("#") && !l.StartsWith("effect")))
            {
                var p = line.Split('\t');
                if (p.Length >= 5 && uint.TryParse(p[0], out var eff) && eff < 100000)
                {
                    double start = double.Parse(p[3].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                    double life = double.Parse(p[4].Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) / 1000.0;
                    capture.Add((eff, p[2], start, start + life));
                }
            }
        }

        var capVotes = new Dictionary<uint, (uint Effect, int Seen, int Hits)>();
        foreach (var (id, h) in hyp)
        {
            var role = h.Keys.FirstOrDefault(k => k is "self-APPLY" or "self-REMOVE");
            if (role == null)
            {
                continue;
            }

            uint x = h[role];
            var moments = capture.Where(c => c.Effect == x).Select(c => (c.Entity, T: role == "self-APPLY" ? c.Start : c.End)).ToList();
            if (moments.Count == 0)
            {
                continue;
            }

            var counts = new Dictionary<uint, int>();
            foreach (var m in moments)
            {
                foreach (var e in capture.Where(c => c.Entity == m.Entity && c.Effect != x && Math.Abs(c.End - m.T) <= 0.15 && c.End > c.Start).Select(c => c.Effect).Distinct())
                {
                    counts[e] = counts.GetValueOrDefault(e) + 1;
                }
            }

            var best = counts.OrderByDescending(kv => kv.Value).FirstOrDefault();
            if (best.Value > 0 && counts.Count(kv => kv.Value == best.Value) == 1)
            {
                capVotes[id] = (best.Key, moments.Count, best.Value);
            }
        }

        sb.Append($"\n## Capture co-occurrence (removed within 150 ms of the owning effect's apply/remove)\n\nKnown commands: {known.Count(k => capVotes.ContainsKey(k.Key))} voted, {known.Count(k => capVotes.TryGetValue(k.Key, out var v) && v.Effect == k.Value)} correct.\n\n");
        foreach (var (id, v) in capVotes.OrderBy(k => k.Key))
        {
            sb.Append($"- {id} ({where.GetValueOrDefault(id)}) → {v.Effect}: {v.Hits}/{v.Seen}{(known.TryGetValue(id, out var ke) ? $" [known {ke}]" : string.Empty)}\n");
        }

        sb.Append("\n## Coverage of each hypothesis over all commands\n\n");
        foreach (var k in keys)
        {
            sb.Append($"- {k}: {hyp.Count(h => h.Value.ContainsKey(k))}\n");
        }

        sb.Append($"- none: {hyp.Count(h => h.Value.Count == 0)}\n");
        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "REMOVE_EFFECT.md"), sb.ToString());
    }

    private static uint? EffectOf(object def)
    {
        var p = def.GetType().GetProperty("EffectId");
        if (p == null)
        {
            return null;
        }

        var v = p.GetValue(def);
        return v == null ? null : Convert.ToUInt32(v);
    }
}

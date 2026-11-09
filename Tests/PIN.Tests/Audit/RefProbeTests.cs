using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.apt;
using GameServer.Systems.Aptitude;
using Xunit;
using CommandType = GameServer.Systems.Aptitude.CommandType;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9 research aid: reverse references. For every id listed in _scratch/audit/probe_refs.txt ("id label" per
/// line), finds every command whose EffectId / AbilityId-like parameter holds it, prints the chain that command sits in and
/// walks the owners up (ability root, status-effect phase, or the command that calls the chain), 4 levels deep.
/// Output: _scratch/audit/_ref_probe.txt (not kept in research/).
/// </summary>
[Collection("StaticDB")]
public class RefProbeTests
{
    private static readonly string[] RefProps = ["EffectId", "SelfEffectId", "AbilityId", "LandedAbility", "CompletedAbility", "DeathAbility", "StatusfxId"];
    private static readonly string[] ChainProps = ["Chain", "IfChain", "ThenChain", "ElseChain", "PreApplyChain", "AndChain", "NegateChain", "OrChain", "AChain", "BChain", "BodyChain", "ConditionChain"];

    [Fact]
    public void Probe_References()
    {
        var root = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir)!)!;
        var input = Path.Combine(root, "_scratch", "audit", "probe_refs.txt");
        if (!AuditSdb.Available || !File.Exists(input))
        {
            return;
        }

        var wanted = new Dictionary<uint, string>();
        var paramFilters = new List<(string Prop, double Value, string Type)>();
        var dumpEffects = new List<uint>();
        foreach (var line in File.ReadAllLines(input).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')))
        {
            if (line.StartsWith("effect:"))
            {
                dumpEffects.Add(uint.Parse(line[7..].Trim().Split(' ')[0]));
                continue;
            }

            if (line.StartsWith("param:"))
            {
                // "param:Prop=Value [CommandType]": every command whose parameter Prop equals Value
                var pp = line[6..].Split(' ', 2);
                var kv = pp[0].Split('=');
                paramFilters.Add((kv[0], double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture), pp.Length > 1 ? pp[1].Trim() : string.Empty));
                continue;
            }

            var parts = line.Split(' ', 2);
            if (uint.TryParse(parts[0], out var id))
            {
                wanted[id] = parts.Length > 1 ? parts[1] : parts[0];
            }
        }

        _ = AuditSdb.Raw;
        var baseDefs = AuditSdb.SdbDict<BaseCommandDef>("_baseCommandDef");
        var prev = new Dictionary<uint, uint>();
        foreach (var b in baseDefs.Values.Where(b => b.Next != 0))
        {
            prev.TryAdd(b.Next, b.Id);
        }

        var walker = new AptitudeGraphWalker();
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var owners = new Dictionary<uint, List<string>>();
        void Own(uint chain, string what)
        {
            if (chain == 0)
            {
                return;
            }

            if (!owners.TryGetValue(chain, out var l))
            {
                owners[chain] = l = new List<string>();
            }

            if (l.Count < 6)
            {
                l.Add(what);
            }
        }

        foreach (var a in AuditSdb.SdbDict<AbilityData>("_abilityData").Values)
        {
            Own(a.Chain, $"ABILITY {a.Id} '{AuditSdb.AbilityName(a.Id)}' ROOT");
        }

        foreach (var e in AuditSdb.SdbDict<StatusEffectData>("_statusEffectData").Values)
        {
            Own(e.ApplyChain, $"effect {e.Id} APPLY");
            Own(e.RemoveChain, $"effect {e.Id} REMOVE");
            Own(e.UpdateChain, $"effect {e.Id} UPDATE");
            Own(e.DurationChain, $"effect {e.Id} DURATION");
        }

        var hits = new List<(uint Cmd, uint Subtype, uint Value, string Prop)>();
        foreach (var b in baseDefs.Values)
        {
            object? def;
            try
            {
                var cmd = shard.Abilities.Factory.LoadCommand(b.Id, b.Subtype);
                def = cmd == null ? null : AptitudeGraphWalker.GetDef(cmd);
            }
            catch (Exception)
            {
                continue;
            }

            if (def == null)
            {
                continue;
            }

            foreach (var p in def.GetType().GetProperties())
            {
                object? v;
                try
                {
                    v = p.GetValue(def);
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (var pf in paramFilters)
                {
                    if (pf.Prop == p.Name && (pf.Type.Length == 0 || pf.Type == ((CommandType)b.Subtype).ToString()) && v != null && v is not string && v is IConvertible
                        && Math.Abs(Convert.ToDouble(v) - pf.Value) < 1e-6)
                    {
                        var key = 4000000000u + (uint)paramFilters.IndexOf(pf);
                        wanted.TryAdd(key, $"param {pf.Prop}={pf.Value} {pf.Type}");
                        hits.Add((b.Id, b.Subtype, key, p.Name));
                    }
                }

                if (v is not (uint or int or ushort or byte))
                {
                    continue;
                }

                var u = v is int iv ? unchecked((uint)iv) : Convert.ToUInt32(v);
                if (ChainProps.Contains(p.Name))
                {
                    Own(u, $"{(CommandType)b.Subtype}#{b.Id}.{p.Name}");
                }
                else if (RefProps.Contains(p.Name) && wanted.ContainsKey(u))
                {
                    hits.Add((b.Id, b.Subtype, u, p.Name));
                }
            }
        }

        uint Head(uint id)
        {
            int guard = 0;
            while (prev.TryGetValue(id, out var p) && guard++ < 500)
            {
                id = p;
            }

            return id;
        }

        string ChainText(uint head) => string.Join("; ", walker.LoadChainCommands(head).Select(c => ChainContextDumpTests.Describe(c.Cmd, c.Subtype)));

        var sb = new StringBuilder("# Reverse reference probe (generated)\n\n");
        foreach (var grp in hits.GroupBy(h => h.Value).OrderBy(g => g.Key))
        {
            sb.Append($"## {grp.Key} {wanted[grp.Key]}\n\n");
            foreach (var h in grp.Take(25))
            {
                sb.Append($"- {(CommandType)h.Subtype}#{h.Cmd}.{h.Prop}\n");
                var head = Head(h.Cmd);
                var seen = new HashSet<uint>();
                for (int depth = 0; depth < 5 && head != 0 && seen.Add(head); depth++)
                {
                    var own = owners.GetValueOrDefault(head) ?? new List<string>();
                    sb.Append($"  {new string(' ', depth * 2)}chain {head} [{string.Join(" | ", own)}]: {ChainText(head)}\n");
                    var up = own.Select(o => System.Text.RegularExpressions.Regex.Match(o, @"#(\d+)\.")).FirstOrDefault(m => m.Success);
                    if (up == null)
                    {
                        break;
                    }

                    head = Head(uint.Parse(up.Groups[1].Value));
                }
            }

            sb.Append('\n');
        }

        var allEffects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        foreach (var fx in dumpEffects)
        {
            if (!allEffects.TryGetValue(fx, out var se))
            {
                continue;
            }

            sb.Append($"## effect {fx} '{AuditSdb.Text(se.NameId)}' (hidden {se.Hidden}, maxStack {se.MaxStackCount}, tags {string.Join(",", (IEnumerable<uint>?)GameServer.StaticDB.SDBInterface.GetStatusEffectTag(fx) ?? Array.Empty<uint>())})\n\n");
            foreach (var (phase, ch) in new[] { ("APPLY", se.ApplyChain), ("UPDATE", se.UpdateChain), ("DURATION", se.DurationChain), ("REMOVE", se.RemoveChain) })
            {
                if (ch != 0)
                {
                    sb.Append($"- {phase} {ch}: {ChainText(ch)}\n");
                }
            }

            sb.Append('\n');
        }

        Directory.CreateDirectory(Path.Combine(root, "_scratch", "audit"));
        File.WriteAllText(Path.Combine(root, "_scratch", "audit", "_ref_probe.txt"), sb.ToString());
    }
}

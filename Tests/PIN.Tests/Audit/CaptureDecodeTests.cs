using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aero.Gen;
using Aero.Protocol;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: decodes the retail 2016-11-15 gameplay capture (same protocol as the 1.7 client: Matrix raw 47464,
/// GSS raw 19551 = V74) into research/captures/. Skipped when the capture is not present locally.
/// </summary>
public class CaptureDecodeTests
{
    public static readonly string CaptureDir = System.IO.Path.Combine(global::PIN.Tests.RepoPaths.Root, @"_scratch\captures");
    private readonly ITestOutputHelper _out;

    public CaptureDecodeTests(ITestOutputHelper output) => _out = output;

    public static string OutDir(string name)
    {
        var dir = Path.Combine(Path.GetDirectoryName(AuditSdb.OutDir)!, "captures", name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Decode_Retail_2016_Capture()
    {
        var path = Path.Combine(CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path))
        {
            _out.WriteLine("capture not present, skipped");
            return;
        }

        var dir = OutDir("2016-11-15");
        var counts = new Dictionary<(bool, string), (int Count, int Failed)>();
        var log = new StringBuilder();
        double t0 = 0;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            if (t0 == 0)
            {
                t0 = d.Time;
            }

            bool ok = true;
            string body = null;
            if (d.Message is IAeroViewInterface)
            {
                body = null; // views are handled by the view tracker
            }
            else if (d.Message != null && d.Channel != 1)
            {
                ok = CaptureDecoder.TryUnpack(d.Message, d.Raw.AsSpan(9));
                body = ok ? CaptureDecoder.Dump(d.Message) : Convert.ToHexString(d.Raw.AsSpan(9));
            }
            else if (d.Message != null)
            {
                body = CaptureDecoder.Dump(d.Message);
            }
            else
            {
                body = Convert.ToHexString(d.Raw.AsSpan(Math.Min(9, d.Raw.Length)));
            }

            var key = (d.FromServer, d.Message is IAeroViewInterface ? $"{d.Name} [view mid {d.MessageId}]" : d.Name);
            var c = counts.GetValueOrDefault(key);
            counts[key] = (c.Count + 1, c.Failed + (ok ? 0 : 1));

            if (body != null && !IsSpam(d.Name))
            {
                log.Append((d.Time - t0).ToString("F3")).Append('\t').Append(d.FromServer ? "S>C" : "C>S").Append('\t')
                   .Append(d.Channel).Append('\t').Append(d.EntityId.ToString("X16")).Append('\t').Append(d.Name)
                   .Append(ok ? string.Empty : " (unpack failed)").Append('\t').Append(body).Append('\n');
            }
        }

        File.WriteAllText(Path.Combine(CaptureDir, "2016-11-15.messages.log"), log.ToString()); // 150 MB: kept out of research/
        var sb = new StringBuilder("# 2016-11-15 retail capture — message census\n\n| Dir | Message | Count | Unpack failed |\n|---|---|---|---|\n");
        foreach (var kv in counts.OrderBy(k => k.Key.Item1).ThenByDescending(k => k.Value.Count))
        {
            sb.Append($"| {(kv.Key.Item1 ? "S>C" : "C>S")} | {kv.Key.Item2} | {kv.Value.Count} | {kv.Value.Failed} |\n");
        }

        File.WriteAllText(Path.Combine(dir, "CENSUS.md"), sb.ToString());
        Assert.NotEmpty(counts);
    }

    /// <summary>Checks how ProjectileHitReported relates to client traces (PRNG.Trace of FireWeaponProjectile).</summary>
    [Fact]
    public void Analyse_ProjectileHitReported()
    {
        var path = Path.Combine(CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path))
        {
            return;
        }

        var traces = new Dictionary<ushort, List<uint>>();
        var reported = new HashSet<ushort>();
        var sb = new StringBuilder("TraceRef\tUnk2\tUnk3\tclientReported\tcandidateTraces(hex)\tbyte2Match\n");
        int total = 0, known = 0, byte2 = 0, byte3 = 0;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            if (d.Message is AeroMessages.GSS.Character.Command.FireWeaponProjectile fwp && CaptureDecoder.TryUnpack(fwp, d.Raw.AsSpan(9)))
            {
                for (byte round = 0; round < 12; round++)
                {
                    uint tr = GameServer.Systems.PRNG.PRNG.Trace(fwp.Time, round);
                    ushort lo = (ushort)tr;
                    if (!traces.TryGetValue(lo, out var l))
                    {
                        traces[lo] = l = new List<uint>();
                    }

                    l.Add(tr);
                }
            }
            else if (d.Message is AeroMessages.GSS.Character.Command.ReportProjectileHit rph && CaptureDecoder.TryUnpack(rph, d.Raw.AsSpan(9)))
            {
                reported.Add(rph.TraceRef);
            }
            else if (d.Message is AeroMessages.GSS.Character.Event.ProjectileHitReported phr && CaptureDecoder.TryUnpack(phr, d.Raw.AsSpan(9)))
            {
                total++;
                var cands = traces.GetValueOrDefault(phr.TraceRef) ?? new List<uint>();
                bool m2 = cands.Any(t => (byte)(t >> 16) == phr.Unk2);
                bool m3 = cands.Any(t => (byte)(t >> 24) == phr.Unk2);
                known += cands.Count > 0 ? 1 : 0;
                byte2 += m2 ? 1 : 0;
                byte3 += m3 ? 1 : 0;
                sb.Append($"{phr.TraceRef}\t{phr.Unk2}\t{phr.Unk3}\t{reported.Contains(phr.TraceRef)}\t{string.Join(",", cands.Select(t => t.ToString("X8")))}\t{m2}/{m3}\n");
            }
        }

        sb.Insert(0, $"# ProjectileHitReported: {total} total, {known} match a client FireWeaponProjectile trace, {byte2} Unk2==trace byte2, {byte3} Unk2==trace byte3\n");
        File.WriteAllText(Path.Combine(OutDir("2016-11-15"), "projectile_hit_reported.tsv"), sb.ToString());
    }

    /// <summary>
    /// Tracks the StatusEffects_N slots of every Character CombatController/CombatView through keyframes (msg 3/4) and
    /// updates (msg 1) and writes each status effect's observed lifetime: research/captures/2016-11-15/status_effects.tsv.
    /// </summary>
    [Fact]
    public void Extract_Status_Effect_Lifetimes()
    {
        var path = Path.Combine(CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path))
        {
            return;
        }

        var views = new Dictionary<(ulong, byte), IAero>();
        int keyframeFailures = 0;
        var active = new Dictionary<(ulong Entity, int Slot), (uint Effect, double Since, string Kind)>();
        var rows = new List<string>();
        double t0 = 0;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            t0 = t0 == 0 ? d.Time : t0;
            if (!d.FromServer || d.Message is not IAeroViewInterface || !(d.Name.EndsWith("Character.Controller.CombatController") || d.Name.EndsWith("Character.View.CombatView")))
            {
                continue;
            }

            var key = (d.EntityId, d.Typecode);
            var kind = d.Name.Contains("Controller") ? "self" : "other";
            if (d.MessageId is 3 or 4)
            {
                var v = CaptureDecoder.NewView(d.Typecode);
                if (v == null)
                {
                    continue;
                }

                if (!CaptureDecoder.TryUnpack(v, d.Raw.AsSpan(9)))
                {
                    keyframeFailures++;
                }

                views[key] = v;
            }
            else if (d.MessageId == 1)
            {
                if (!views.TryGetValue(key, out var existing))
                {
                    // no (decodable) keyframe seen: changes still carry every status effect slot they touch
                    existing = CaptureDecoder.NewView(d.Typecode);
                    if (existing == null)
                    {
                        continue;
                    }

                    views[key] = existing;
                }

                try
                {
                    ((IAeroViewInterface)existing).UnpackChanges(d.Raw.AsSpan(9));
                }
                catch
                {
                    continue;
                }
            }
            else
            {
                continue;
            }

            var view = views[key];
            for (int slot = 0; slot < 32; slot++)
            {
                var prop = view.GetType().GetProperty($"StatusEffects_{slot}Prop");
                if (prop == null)
                {
                    break;
                }

                var val = prop.GetValue(view) as AeroMessages.GSS.StatusEffectData?;
                uint effect = val?.Id ?? 0;
                var sk = (d.EntityId, slot);
                if (active.TryGetValue(sk, out var cur) && cur.Effect != effect)
                {
                    rows.Add($"{cur.Effect}\t{cur.Kind}\t{d.EntityId:X16}\t{(cur.Since - t0):F3}\t{(d.Time - cur.Since) * 1000:F0}");
                    active.Remove(sk);
                }

                if (effect != 0 && !active.ContainsKey(sk))
                {
                    active[sk] = (effect, d.Time, kind);
                }
            }
        }

        var sb = new StringBuilder($"# keyframe unpack failures: {keyframeFailures}\neffect\tview\tentity\tstart_s\tlifetime_ms\n");
        rows.ForEach(r => sb.Append(r).Append('\n'));
        File.WriteAllText(Path.Combine(OutDir("2016-11-15"), "status_effects.tsv"), sb.ToString());
    }

    /// <summary>Full dump of every UnlocksUpdate (the login one lists every unlock group of a retail character).</summary>
    [Fact]
    public void Dump_Retail_Unlocks()
    {
        var path = Path.Combine(CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path))
        {
            return;
        }

        var sb = new StringBuilder("# UnlocksUpdate messages of the retail 2016-11-15 capture\n\nUnk1 = chassis item id for per-frame unlocks (absent = global), Unk2 = timestamp (statusfx), Unk3 = string.\n");
        double t0 = 0;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            t0 = t0 == 0 ? d.Time : t0;
            if (d.Message is not AeroMessages.GSS.Character.Event.UnlocksUpdate u)
            {
                continue;
            }

            File.AppendAllText(Path.Combine(CaptureDir, "unlocks_raw.hex"), Convert.ToHexString(d.Raw.AsSpan(9)) + "\n");
            if (!CaptureDecoder.TryUnpack(u, d.Raw.AsSpan(9)))
            {
                continue;
            }

            sb.Append($"\n## t={d.Time - t0:F1}s ClearExistingData={u.ClearExistingData}\n");
            foreach (var g in u.Groups ?? [])
            {
                sb.Append($"\n### {g.Key} (+{g.AddEntries?.Length ?? 0} / -{g.RemEntries?.Length ?? 0})\n");
                foreach (var e in g.AddEntries ?? [])
                {
                    sb.Append($"+ {e.UnlockId}{(e.HaveUnk1 == 1 ? $" frame={e.Unk1}" : string.Empty)}{(e.HaveUnk2 == 1 ? $" t={e.Unk2}" : string.Empty)}{(e.HaveUnk3 == 1 ? $" s={e.Unk3}" : string.Empty)}\n");
                }

                foreach (var e in g.RemEntries ?? [])
                {
                    sb.Append($"- {e.CertId}{(e.HaveUnk2 == 1 ? $" t={e.Unk2}" : string.Empty)}\n");
                }
            }
        }

        File.WriteAllText(Path.Combine(OutDir("2016-11-15"), "UNLOCKS.md"), sb.ToString());
    }

    private static bool IsSpam(string name) =>
        name.Contains("MovementInput") || name.Contains("tc0-mid8") || name.Contains("ConfirmedPoseUpdate") || name.Contains("tc251-mid19") || name.Contains("MovementView") || name.EndsWith("ServerTime") || name.Contains("Movement.");
}

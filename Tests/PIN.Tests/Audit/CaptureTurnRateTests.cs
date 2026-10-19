using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aero.Gen;
using Aero.Protocol;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>QA 2026-10-15 (Charge pitch lock): the recording player's CombatController MaxTurnRate / TurnSpeed /
/// GravityMult values over the retail capture, plus Charge activations. Output: _scratch/captures/turnrate.txt</summary>
[Collection("StaticDB")]
public class CaptureTurnRateTests
{
    private static string Dump(object o, int depth)
    {
        if (o == null) return "null";
        var t = o.GetType();
        if (t.IsPrimitive || o is string || t.IsEnum || depth > 3) return o.ToString()!;
        if (o is System.Numerics.Vector3 v) return $"({v.X:F3},{v.Y:F3},{v.Z:F3})";
        if (o is System.Numerics.Quaternion q) return $"q({q.X:F3},{q.Y:F3},{q.Z:F3},{q.W:F3})";
        var parts = new List<string>();
        foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (f.Name.Contains("Debug") || f.Name.Contains("Logs")) continue;
            parts.Add(f.Name + "=" + Dump(f.GetValue(o)!, depth + 1));
        }

        return "{" + string.Join(",", parts) + "}";
    }

    [Fact]
    public void Extract_TurnRate_Timeline()
    {
        var path = Path.Combine(CaptureDecodeTests.CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path))
        {
            return;
        }

        var views = new Dictionary<(ulong, byte), IAero>();
        var sb = new StringBuilder();
        double t0 = 0;
        string last = string.Empty;
        int poses = 0;
        var prev = new Dictionary<string, string>();
        var ownViews = new Dictionary<string, int>();
        var gibViews = new Dictionary<(ulong, byte), IAero>();
        var gibSeen = new SortedSet<string>();
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            t0 = t0 == 0 ? d.Time : t0;
            double t = d.Time - t0;
            if (d.FromServer && d.Name == "Character.View.ObserverView" && d.Channel is 2 or 3)
            {
                var gk = (d.EntityId, d.Typecode);
                if (d.MessageId == 3)
                {
                    var gv = CaptureDecoder.NewView(d.Typecode);
                    if (gv != null && CaptureDecoder.TryUnpack(gv, d.Raw.AsSpan(9))) gibViews[gk] = gv;
                }
                else if (d.MessageId == 1 && gibViews.TryGetValue(gk, out var gex))
                {
                    try { ((IAeroViewInterface)gex).UnpackChanges(d.Raw.AsSpan(9)); } catch { }
                }

                if (gibViews.TryGetValue(gk, out var gcur))
                {
                    var gp = gcur.GetType().GetProperty("GibVisualsIDProp")?.GetValue(gcur);
                    var gid = gp?.GetType().GetField("Id")?.GetValue(gp)?.ToString();
                    var st = gcur.GetType().GetProperty("StaticInfoProp")?.GetValue(gcur);
                    var cti = st?.GetType().GetField("CharacterTypeId")?.GetValue(st)?.ToString();
                    var nm = st?.GetType().GetField("DisplayName")?.GetValue(st)?.ToString();
                    if (gid != null && gid != "0") gibSeen.Add($"{gid} type={cti} name={nm}");
                }
            }

            if (d.FromServer && (d.EntityId & ~0xFFUL) == 0x7F3CB864AB349200UL && d.Channel is 2 or 3)
            {
                var k = $"{d.Name} mid{d.MessageId} tc{d.Typecode}";
                ownViews[k] = ownViews.GetValueOrDefault(k) + 1;
                if (d.MessageId == 3 && d.Name.Contains(".View."))
                {
                    var ov = CaptureDecoder.NewView(d.Typecode);
                    if (ov != null && CaptureDecoder.TryUnpack(ov, d.Raw.AsSpan(9)))
                    {
                        var ob = new StringBuilder($"{t:F3} OWNVIEW {d.Name}\n");
                        foreach (var pr in ov.GetType().GetProperties())
                        {
                            if (!pr.Name.EndsWith("Prop")) continue;
                            try { ob.AppendLine($"  {pr.Name}={System.Text.Json.JsonSerializer.Serialize(pr.GetValue(ov), new System.Text.Json.JsonSerializerOptions { IncludeFields = true, MaxDepth = 12 })}"); } catch (Exception ex) { ob.AppendLine($"  {pr.Name}=<{ex.GetType().Name}>"); }
                        }

                        File.AppendAllText(Path.Combine(CaptureDecodeTests.CaptureDir, "own_views.txt"), ob.ToString());
                    }
                }
            }
            if (d.Message != null && d.Channel is 2 or 3 && (d.Name.EndsWith("ConfirmedPoseUpdate") || d.Name.EndsWith("MovementInput") || d.Name.Contains("ForcedMovement")) && (t < 17 || (t > 93.5 && t < 97)))
            {
                CaptureDecoder.TryUnpack(d.Message, d.Raw.AsSpan(9));
            }
            if (t > 93.8 && t < 95.5 && !d.Name.EndsWith("ConfirmedPoseUpdate") && !d.Name.EndsWith("MovementInput") && !d.Name.Contains("Keyframe") && d.Channel is 2 or 3)
            {
                if (d.Message != null && d.MessageId > 4) CaptureDecoder.TryUnpack(d.Message, d.Raw.AsSpan(9));
                sb.AppendLine($"{t:F3} ALL {(d.FromServer ? "S>C" : "C>S")} ch{d.Channel} tc{d.Typecode} mid{d.MessageId} ent{d.EntityId:X} {d.Name} {(d.MessageId > 4 ? Dump(d.Message!, 0) : "len" + d.Raw.Length)}");
            }

            if (d.FromServer && d.Name.EndsWith("AbilityActivated"))
            {
                sb.AppendLine($"{t:F3} {d.Name}");
            }

            if (d.FromServer && d.Name.EndsWith("ConfirmedPoseUpdate") && ((t > 93.5 && t < 97) || poses++ < 3))
            {
                sb.AppendLine($"{t:F3} POSE {Dump(d.Message, 0)}");
            }

            if (!d.FromServer && d.Name.Contains("MovementInput") && t > 93.5 && t < 97)
            {
                sb.AppendLine($"{t:F3} C2S {d.Name} {Dump(d.Message, 0)}");
            }

            if (d.FromServer && d.Name.EndsWith("ForcedMovementCancelled"))
            {
                sb.AppendLine($"{t:F3} ForcedMovementCancelled");
            }

            if (!d.FromServer || !d.Name.EndsWith("Character.Controller.CombatController") || d.Message is not IAeroViewInterface)
            {
                continue;
            }

            var key = (d.EntityId, d.Typecode);
            if (d.MessageId is 3 or 4)
            {
                var v = CaptureDecoder.NewView(d.Typecode);
                if (v == null)
                {
                    continue;
                }

                bool ok = CaptureDecoder.TryUnpack(v, d.Raw.AsSpan(9));
                sb.AppendLine($"{t:F3} KEYFRAME ok={ok}");

                views[key] = v;
                sb.AppendLine($"{t:F3} KEYFRAME");
            }
            else if (d.MessageId == 1 && views.TryGetValue(key, out var existing))
            {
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
            if (t > 93.8 && t < 96)
            {
                foreach (var pr in view.GetType().GetProperties())
                {
                    if (!pr.Name.EndsWith("Prop")) continue;
                    string val;
                    try { val = Dump(pr.GetValue(view)!, 0); } catch { continue; }
                    if (!prev.TryGetValue(pr.Name, out var old) || old != val)
                    {
                        sb.AppendLine($"{t:F3} CC {pr.Name}={val}");
                        prev[pr.Name] = val;
                    }
                }
            }
            else if (t < 93.8)
            {
                foreach (var pr in view.GetType().GetProperties())
                {
                    if (!pr.Name.EndsWith("Prop")) continue;
                    try { prev[pr.Name] = Dump(pr.GetValue(view)!, 0); } catch { }
                }
            }

            string S(string n)
            {
                var o = view.GetType().GetProperty(n + "Prop")?.GetValue(view);
                if (o == null) return "null";
                var ty = o.GetType();
                return $"{ty.GetField("Value")?.GetValue(o)}@{ty.GetField("Time")?.GetValue(o)}";
            }

            var cur = $"MaxTurnRate={S("MaxTurnRate")} TurnSpeed={S("TurnSpeed")} Gravity={S("GravityMult")} RunSpeed={S("RunSpeedMult")}";
            if (cur != last)
            {
                sb.AppendLine($"{t:F3} {cur}");
                last = cur;
            }
        }

        foreach (var kv in ownViews.OrderByDescending(k => k.Value)) sb.AppendLine($"OWN {kv.Value} {kv.Key}");
        File.WriteAllLines(Path.Combine(CaptureDecodeTests.CaptureDir, "gib_visuals.txt"), gibSeen);
        File.WriteAllText(Path.Combine(CaptureDecodeTests.CaptureDir, "turnrate.txt"), sb.ToString());
    }
}

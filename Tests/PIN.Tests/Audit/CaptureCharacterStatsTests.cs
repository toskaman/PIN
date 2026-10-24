using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aero.Gen;
using Aero.Protocol;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9: the recording player's BaseController CharacterStats (item attributes, weapon A / B attributes,
/// attribute categories 1 / 2) and CurrentEquipment chassis at every change, as the retail server computed them for
/// the real loadouts (items with their instance modules). Output: research/captures/2016-11-15/CHARACTER_STATS.md and
/// character_stats.json (one entry per distinct chassis).
/// </summary>
[Collection("StaticDB")]
public class CaptureCharacterStatsTests
{
    public sealed class Snapshot
    {
        public double Time { get; set; }
        public uint Chassis { get; set; }
        public int Loadout { get; set; }
        public string Levels { get; set; } = string.Empty;
        public Dictionary<ushort, float> Items { get; set; } = new();
        public Dictionary<ushort, float> WeaponA { get; set; } = new();
        public Dictionary<ushort, float> WeaponB { get; set; } = new();
        public Dictionary<ushort, float> Categories1 { get; set; } = new();
        public Dictionary<ushort, float> Categories2 { get; set; } = new();
    }

    public static string JsonPath => Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "character_stats.json");

    private static Dictionary<ushort, float> D(AeroMessages.GSS.StatsData[]? a) => (a ?? []).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Last().Value);

    [Fact]
    public void Extract_Character_Stats()
    {
        var path = Path.Combine(CaptureDecodeTests.CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path) || !AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var views = new Dictionary<(ulong, byte), IAero>();
        var snaps = new List<Snapshot>();
        var multipliers = new Dictionary<string, int>();
        string lastKey = string.Empty;
        double t0 = 0;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            t0 = t0 == 0 ? d.Time : t0;
            bool combat = d.Name.EndsWith("Character.Controller.CombatController");
            if (!d.FromServer || !(combat || d.Name.EndsWith("Character.Controller.BaseController")) || d.Message is not IAeroViewInterface)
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

                CaptureDecoder.TryUnpack(v, d.Raw.AsSpan(9));
                views[key] = v;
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
            if (combat)
            {
                foreach (var n in new[] { "RunSpeedMult", "FwdRunSpeedMult", "JumpHeightMult", "GravityMult", "WeaponDamageDealtMod", "FireRateModifier" })
                {
                    var mv = view.GetType().GetProperty(n + "Prop")?.GetValue(view);
                    var val = mv == null ? "null" : AuditSdb.MemberString(mv, "Value");
                    multipliers[$"{n}={val}"] = multipliers.GetValueOrDefault($"{n}={val}") + 1;
                }

                continue;
            }

            if (view.GetType().GetProperty("CharacterStatsProp")?.GetValue(view) is not AeroMessages.GSS.CharacterStatsData cs)
            {
                continue;
            }

            var eq = view.GetType().GetProperty("CurrentEquipmentProp")?.GetValue(view);
            uint chassis = 0;
            if (eq is AeroMessages.GSS.Character.EquipmentData ed)
            {
                chassis = ed.Chassis.SdbId;
            }

            var loadout = view.GetType().GetProperty("SelectedLoadoutProp")?.GetValue(view) is int sl ? sl : 0;
            string Lv(string n) => view.GetType().GetProperty(n + "Prop")?.GetValue(view)?.ToString() ?? "?";
            var levels = $"Level {Lv("Level")}, EffectiveLevel {Lv("EffectiveLevel")}, ScalingLevel {Lv("ScalingLevel")}, EliteLevel {Lv("EliteLevel")}";
            var snap = new Snapshot { Time = d.Time - t0, Chassis = chassis, Loadout = loadout, Levels = levels, Items = D(cs.ItemAttributes), WeaponA = D(cs.WeaponA), WeaponB = D(cs.WeaponB), Categories1 = D(cs.AttributeCategories1), Categories2 = D(cs.AttributeCategories2) };
            var k = System.Text.Json.JsonSerializer.Serialize(new { snap.Chassis, snap.Loadout, snap.Levels, snap.Items, snap.WeaponA, snap.WeaponB, snap.Categories1, snap.Categories2 });
            if (k != lastKey && snap.Items.Count > 0)
            {
                snaps.Add(snap);
                lastKey = k;
            }
        }

        var sb = new StringBuilder($"# Character stats of the recording player (retail capture 2016-11-15)\n\nGenerated by `CaptureCharacterStatsTests`: {snaps.Count} distinct BaseController CharacterStats.\n\n");
        foreach (var s in snaps)
        {
            sb.Append($"## {s.Time:F1}s — chassis {s.Chassis} '{AuditSdb.ItemName(s.Chassis)}', loadout {s.Loadout} ({s.Levels})\n\n");
            void Row(string title, Dictionary<ushort, float> m) => sb.Append($"- {title} ({m.Count}): {string.Join(", ", m.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value:0.###}"))}\n");
            Row("item attributes", s.Items);
            Row("weapon A", s.WeaponA);
            Row("weapon B", s.WeaponB);
            Row("categories 1", s.Categories1);
            Row("categories 2", s.Categories2);
            sb.Append('\n');
        }

        sb.Append("## CombatController movement / combat multipliers (value: view updates)\n\n");
        foreach (var kv in multipliers.OrderBy(k => k.Key))
        {
            sb.Append($"- {kv.Key}: {kv.Value}\n");
        }

        File.WriteAllText(Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "CHARACTER_STATS.md"), sb.ToString());
        File.WriteAllText(JsonPath, System.Text.Json.JsonSerializer.Serialize(snaps.GroupBy(s => (s.Chassis, s.Loadout)).Select(g => g.Last()), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}

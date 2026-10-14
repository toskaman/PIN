using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: per-chassis class certificates. The retail login UnlocksUpdate (2016-11-15 capture) gives every owned chassis
/// its archetype certificate ("Assault Type" 732, ...) and its frame certificate ("Firecat - Assault Type" 733, ...;
/// base Accord frames get "Accord Assault Type" 1373, ...), sent per frame (UnlockGroupEntry.Unk1 = chassis id).
/// Items of a class require that certificate (dbitems::ItemCertificateRequirements) and the client greys them out
/// without it (lib_Items.HasRequiredItemCerts). The mapping is rebuilt from the certificate names and checked against
/// the capture. Output: StaticDB/CustomData/Reconstructed/frame_certificates.json + research/audit/FRAME_CERTIFICATES.md.
/// </summary>
[Collection("StaticDB")]
public class FrameCertificateReconstructionTests
{
    [Fact]
    public void Reconstruct_Frame_Certificates()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var frames = AuditSdb.SdbDict<Battleframe>("_battleframe");
        var certs = AuditSdb.Load<Certificate>("dbitems::Certificate").Select(c => (c.Id, Name: AuditSdb.Text(c.LocalizedNameId).Trim())).ToList();

        var archetypes = new Dictionary<string, uint>();
        var frameCerts = new List<(string Frame, string Arch, uint Id)>();
        var accord = new Dictionary<string, uint>();
        foreach (var (id, name) in certs)
        {
            Match m;
            if ((m = Regex.Match(name, @"^(Assault|Engineer|Biotech|Dreadnaught|Recon) Type$")).Success)
            {
                archetypes.TryAdd(m.Groups[1].Value, id);
            }
            else if ((m = Regex.Match(name, @"^Accord (Assault|Engineer|Biotech|Dreadnaught|Recon) Type$")).Success)
            {
                accord.TryAdd(m.Groups[1].Value, id);
            }
            else if ((m = Regex.Match(name, @"^(.+?)\s+-\s+(Assault|Engineer|Biotech|Dreadnaught|Recon) Type$")).Success)
            {
                frameCerts.Add((m.Groups[1].Value.Trim(), m.Groups[2].Value, id));
            }
        }

        var map = new SortedDictionary<uint, List<uint>>();
        var names = new Dictionary<uint, string>();
        foreach (var chassis in frames.Keys)
        {
            var name = AuditSdb.ItemName(chassis).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            bool pvp = Regex.IsMatch(name, @"^pvp\s+", RegexOptions.IgnoreCase);
            var bare = Regex.Replace(name, @"^pvp\s+", string.Empty, RegexOptions.IgnoreCase).Trim();
            var words = Regex.Split(bare.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 0).ToHashSet();
            var fc = frameCerts.Where(f => words.Contains(f.Frame.ToLowerInvariant())).ToList();
            List<uint>? list = null;
            if (fc.Count == 1)
            {
                list = pvp ? [fc[0].Id] : [archetypes[fc[0].Arch], fc[0].Id];
            }
            else if (archetypes.TryGetValue(bare, out var arch))
            {
                list = pvp ? [arch] : accord.TryGetValue(bare, out var acc) ? [arch, acc] : [arch];
            }

            if (list != null)
            {
                map[chassis] = list;
                names[chassis] = name;
            }
        }

        // retail overrides: the capture is authoritative where it lists a chassis (PvP Dreadnaught 123422 = 741 + 743)
        var retailFile = Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "login_unlocks_by_frame.txt");
        var retailTypeCerts = new Dictionary<uint, List<uint>>();
        if (File.Exists(retailFile))
        {
            foreach (var line in File.ReadAllLines(retailFile))
            {
                var rm = Regex.Match(line, @"^FRAME (\d+) \d+ \[(.*)\]$");
                if (rm.Success)
                {
                    var tc = rm.Groups[2].Value.Split(',').Select(x => uint.Parse(x.Trim())).Where(c => c is >= 732 and <= 749 or >= 1373 and <= 1377).OrderBy(c => c).ToList();
                    if (tc.Count > 0)
                    {
                        retailTypeCerts[uint.Parse(rm.Groups[1].Value)] = tc;
                    }
                }
            }
        }

        // compare with the retail capture
        var cmp = new StringBuilder();
        int agree = 0, total = 0;
        var retail = Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "login_unlocks_by_frame.txt");
        if (File.Exists(retail))
        {
            foreach (var line in File.ReadAllLines(retail))
            {
                var m = Regex.Match(line, @"^FRAME (\d+) \d+ \[(.*)\]$");
                if (!m.Success)
                {
                    continue;
                }

                uint chassis = uint.Parse(m.Groups[1].Value);
                var typeCerts = m.Groups[2].Value.Split(',').Select(s => uint.Parse(s.Trim())).Where(c => c is >= 732 and <= 749 or >= 1373 and <= 1377).OrderBy(c => c).ToList();
                if (typeCerts.Count == 0)
                {
                    continue;
                }

                total++;
                var ours = map.GetValueOrDefault(chassis)?.OrderBy(c => c).ToList() ?? [];
                bool ok = ours.SequenceEqual(typeCerts);
                agree += ok ? 1 : 0;
                cmp.Append($"| {chassis} {AuditSdb.ItemName(chassis)} | {string.Join(",", typeCerts)} | {string.Join(",", ours)} | {(ok ? "=" : "≠")} |\n");
            }
        }

        foreach (var (chassis, tc) in retailTypeCerts)
        {
            map[chassis] = tc;
            names.TryAdd(chassis, AuditSdb.ItemName(chassis));
        }

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        var jsonDir = Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed");
        Directory.CreateDirectory(jsonDir);
        File.WriteAllText(Path.Combine(jsonDir, "frame_certificates.json"), JsonSerializer.Serialize(map.Select(kv => new { chassis = kv.Key, name = names[kv.Key], certificates = kv.Value }), new JsonSerializerOptions { WriteIndented = true }));

        var sb = new StringBuilder("# Per-chassis class certificates (generated)\n\n");
        sb.Append($"Rebuilt from certificate names for {map.Count} chassis; agreement with the retail capture: {agree}/{total} chassis.\n\n");
        sb.Append("| Chassis | Retail (capture) | Reconstructed | |\n|---|---|---|---|\n").Append(cmp);
        sb.Append("\n## Full table\n\n");
        foreach (var (chassis, list) in map)
        {
            sb.Append($"- {chassis} {names[chassis]}: {string.Join(", ", list.Select(c => $"{c} {certs.First(x => x.Id == c).Name}"))}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "FRAME_CERTIFICATES.md"), sb.ToString());
        Assert.True(total == 0 || agree >= total - 1, $"frame certificates disagree with retail: {agree}/{total}");
    }
}

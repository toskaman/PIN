using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: explains the per-frame certificates of the retail login UnlocksUpdate (research/captures/2016-11-15/
/// login_unlocks_by_frame.txt) with SDB data: for each retail certificate, which items require it and which
/// CertificateDeliverableCertificate rows reference it.
/// </summary>
[Collection("StaticDB")]
public class FrameCertEvidenceTests
{
    [Fact]
    public void Explain_Retail_Frame_Certificates()
    {
        var dir = CaptureDecodeTests.OutDir("2016-11-15");
        var src = Path.Combine(dir, "login_unlocks_by_frame.txt");
        if (!AuditSdb.Available || !File.Exists(src))
        {
            return;
        }

        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var reqs = AuditSdb.Load<ItemCertificateRequirements>("dbitems::ItemCertificateRequirements");
        var deliver = AuditSdb.Load<CertificateDeliverableCertificate>("dbitems::CertificateDeliverableCertificate");
        var certs = AuditSdb.Load<Certificate>("dbitems::Certificate").ToDictionary(c => c.Id);
        var types = AuditSdb.Load<CertificateType>("dbitems::CertificateType").ToDictionary(t => t.Id, t => t.Name?.Trim('\0'));

        var byCert = reqs.GroupBy(r => (uint)r.RequiredCertificate).ToDictionary(g => g.Key, g => g.Select(r => r.ItemId).ToList());
        var sb = new StringBuilder("# Retail per-frame certificates explained with SDB data\n\n");
        sb.Append($"CertificateDeliverableCertificate rows: {deliver.Length}; sample: {string.Join(", ", deliver.Take(10).Select(d => $"{d.TargetId}->{d.CertificateId}"))}\n\n");

        foreach (var line in File.ReadAllLines(src).Where(l => l.StartsWith("FRAME ") || l.StartsWith("GLOBAL ")))
        {
            var m = Regex.Match(line, @"^(FRAME (\d+)|GLOBAL) (\d+) \[(.*)\]$");
            if (!m.Success)
            {
                continue;
            }

            var ids = m.Groups[4].Value.Split(',', System.StringSplitOptions.RemoveEmptyEntries).Select(s => uint.Parse(s.Trim())).ToList();
            string head = m.Groups[2].Success ? $"frame {m.Groups[2].Value} {AuditSdb.ItemName(uint.Parse(m.Groups[2].Value))}" : "global";
            sb.Append($"## {head} ({ids.Count})\n\n| cert | type | name | items requiring it (sample) | delivered by |\n|---|---|---|---|---|\n");
            foreach (var id in ids)
            {
                var c = certs.GetValueOrDefault(id);
                var items = byCert.GetValueOrDefault(id) ?? [];
                var sample = string.Join("; ", items.Take(3).Select(i => $"{i} {AuditSdb.ItemName(i)} (type {roots.GetValueOrDefault(i)?.Type}, class {roots.GetValueOrDefault(i)?.ClassCertId})"));
                var by = string.Join(",", deliver.Where(d => d.CertificateId == id).Select(d => d.TargetId).Take(5));
                sb.Append($"| {id} | {(c != null ? types.GetValueOrDefault(c.CertType) : "?")} | {AuditSdb.Text(c?.LocalizedNameId ?? 0).Replace('|', '/')} | {items.Count}: {sample.Replace('|', '/')} | {by} |\n");
            }

            sb.Append('\n');
        }

        File.WriteAllText(Path.Combine(dir, "FRAME_CERTS.md"), sb.ToString());
    }
}

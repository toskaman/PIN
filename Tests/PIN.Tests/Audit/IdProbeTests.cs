using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9 research aid: dumps every SDB row that holds one of the ids listed in _scratch/audit/probe_ids.txt
/// (one "id label" per line; a line "col:name" restricts the next ids to columns whose resolved name contains it).
/// Column names are resolved with the FFnv32 name list. Output: _scratch/audit/_id_probe.txt (not kept in research/).
/// </summary>
[Collection("StaticDB")]
public class IdProbeTests
{
    [Fact]
    public void Probe_Listed_Ids()
    {
        var root = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir)!)!;
        var input = Path.Combine(root, "_scratch", "audit", "probe_ids.txt");
        if (!AuditSdb.Available || !File.Exists(input))
        {
            return;
        }

        var ids = new Dictionary<uint, (string Label, string Col)>();
        var dumpTables = new List<string>();
        string colFilter = string.Empty;
        foreach (var raw in File.ReadAllLines(input))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("table:"))
            {
                dumpTables.Add(line[6..].Trim());
                continue;
            }

            if (line.StartsWith("col:"))
            {
                colFilter = line[4..].Trim();
                continue;
            }

            var parts = line.Split(' ', 2);
            if (uint.TryParse(parts[0], out var id))
            {
                ids[id] = (parts.Length > 1 ? parts[1] : parts[0], colFilter);
            }
        }

        var sb = new StringBuilder("# SDB id probe (generated)\n\n");
        foreach (var t in AuditSdb.AllTables())
        {
            var tname = AuditSdb.TableName(t);
            if (tname.StartsWith("dblocalization", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cols = AuditSdb.ResolvedColumnNames(t);
            if (dumpTables.Contains(tname) && (t.GetType().GetProperty("Rows")?.GetValue(t) ?? t.GetType().GetField("Rows")?.GetValue(t)) is System.Collections.IEnumerable all)
            {
                sb.Append($"\n## table {tname}\n\n{string.Join(" | ", cols)}\n");
                int n = 0;
                foreach (var ro in all)
                {
                    if (ro is FauFau.Formats.StaticDB.Row rr && n++ < 3000)
                    {
                        sb.Append(string.Join(" | ", Enumerable.Range(0, cols.Count).Select(j => Cell(rr, j)))).Append('\n');
                    }
                }

                sb.Append($"({n} rows)\n\n");
            }

            if ((t.GetType().GetProperty("Rows")?.GetValue(t) ?? t.GetType().GetField("Rows")?.GetValue(t)) is not System.Collections.IEnumerable rows)
            {
                continue;
            }

            int hits = 0;
            foreach (var rowObj in rows)
            {
                if (rowObj is not FauFau.Formats.StaticDB.Row row)
                {
                    continue;
                }

                for (int i = 0; i < cols.Count; i++)
                {
                    uint v;
                    try
                    {
                        if (row[i] is null or string or float or double or System.Collections.IList)
                        {
                            continue;
                        }

                        v = Convert.ToUInt32(row[i]);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (!ids.TryGetValue(v, out var what) || (what.Col.Length > 0 && !cols[i].Contains(what.Col, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    if (hits++ > 60)
                    {
                        break;
                    }

                    var ctx = string.Join(", ", Enumerable.Range(0, cols.Count).Select(j => $"{cols[j]}={Cell(row, j)}"));
                    sb.Append($"- {tname}.{cols[i]} = {v} ({what.Label}) — {ctx}\n");
                }
            }
        }

        Directory.CreateDirectory(Path.Combine(root, "_scratch", "audit"));
        File.WriteAllText(Path.Combine(root, "_scratch", "audit", "_id_probe.txt"), sb.ToString());
    }

    private static string Cell(FauFau.Formats.StaticDB.Row row, int j)
    {
        try
        {
            var c = row[j];
            return c is System.Collections.IList l && c is not string ? "[" + string.Join(" ", l.Cast<object?>().Take(12)) + (l.Count > 12 ? " …" : string.Empty) + "]" : c?.ToString() ?? "null";
        }
        catch (Exception)
        {
            return "?";
        }
    }
}

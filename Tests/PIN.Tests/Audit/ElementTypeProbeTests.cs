using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 8 research aid: which items set the "... Element Type" item attributes (1791 Shield, 1793 Energy Shield,
/// 1794 Shield Wall, 1795 Bulwark, 1805 Turret Mode, 1806 Thunder Dome, 1807 Energy Walls, 1814 Shielded Crater) and to
/// what value — the register the elemental DeployableSpawn branches compare. Output: research/audit/_element_types.txt
/// </summary>
[Collection("StaticDB")]
public class ElementTypeProbeTests
{
    private static readonly uint[] Attributes = [1791, 1793, 1794, 1795, 1805, 1806, 1807, 1814];

    [Fact]
    public void Probe_Element_Type_Attributes()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var sb = new StringBuilder("# Element type item attributes (generated)\n\n");
        foreach (var t in AuditSdb.AllTables())
        {
            var cols = AuditSdb.ResolvedColumnNames(t);
            int attr = cols.IndexOf("attribute_id");
            if (attr < 0)
            {
                continue;
            }

            if ((t.GetType().GetProperty("Rows")?.GetValue(t) ?? t.GetType().GetField("Rows")?.GetValue(t)) is not System.Collections.IEnumerable rows)
            {
                continue;
            }

            sb.Append($"## {AuditSdb.TableName(t)}: {string.Join(", ", cols)}\n\n");
            int item = cols.IndexOf("item_id");
            var hits = new List<(uint Attr, string Row, uint Item)>();
            foreach (var ro in rows)
            {
                if (ro is not FauFau.Formats.StaticDB.Row row)
                {
                    continue;
                }

                uint a = Convert.ToUInt32(row[attr]);
                if (Attributes.Contains(a))
                {
                    hits.Add((a, string.Join(", ", cols.Select((c, i) => $"{c}={row[i]}")), item >= 0 ? Convert.ToUInt32(row[item]) : 0u));
                }
            }

            foreach (var h in hits.OrderBy(h => h.Attr).ThenBy(h => h.Row).Where(h => !h.Row.Contains("base=0,") || h.Item == 0).Take(400))
            {
                var ri = h.Item != 0 ? GameServer.StaticDB.SDBInterface.GetRootItem(h.Item) : null;
                sb.Append($"- attr {h.Attr}: {h.Row}{(h.Item != 0 ? $" — item '{AuditSdb.ItemName(h.Item)}': {AuditSdb.Text(ri?.DescriptionId ?? 0).Replace("\n", " ")}" : string.Empty)}\n");
            }

            sb.Append('\n');
        }

        // every other column holding one of these attribute ids (modules, perks, command defs)
        sb.Append("## Other columns holding an element-type attribute id\n\n");
        foreach (var t in AuditSdb.AllTables())
        {
            var cols = AuditSdb.ResolvedColumnNames(t);
            var tname = AuditSdb.TableName(t);
            if ((t.GetType().GetProperty("Rows")?.GetValue(t) ?? t.GetType().GetField("Rows")?.GetValue(t)) is not System.Collections.IEnumerable rows)
            {
                continue;
            }

            if (tname.StartsWith("apt", StringComparison.Ordinal) || tname.StartsWith("dblocalization", StringComparison.Ordinal) || tname == "dbitems::ItemTypeAttributeModifier" || tname == "dbitems::AttributeRange")
            {
                continue;
            }

            var idx = Enumerable.Range(0, cols.Count).Where(i => cols[i] != "id").ToList();

            int n2 = 0;
            foreach (var ro in rows)
            {
                if (ro is not FauFau.Formats.StaticDB.Row row)
                {
                    continue;
                }

                foreach (var i in idx)
                {
                    uint v;
                    try
                    {
                        if (row[i] is null or string or float or double)
                        {
                            continue;
                        }

                        v = Convert.ToUInt32(row[i]);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (Attributes.Contains(v) && n2++ < 60)
                    {
                        sb.Append($"- {tname}.{cols[i]} = {v}: {string.Join(", ", cols.Select((c, j) => $"{c}={row[j]}"))}\n");
                    }
                }
            }
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_element_types.txt"), sb.ToString());
    }
}

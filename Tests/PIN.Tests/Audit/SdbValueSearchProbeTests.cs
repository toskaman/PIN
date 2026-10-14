using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 8 research aid: finds every SDB cell that holds one of the ids of the still-open items (Shield Drone and
/// Support modules, their candidate monsters, the unnamed founder / reward boost abilities and items, the Call Down
/// Turret deployables). Monster ids are only matched in columns whose name refers to monsters / NPCs / spawns.
/// Output: research/audit/_sdb_value_search.txt
/// </summary>
[Collection("StaticDB")]
public class SdbValueSearchProbeTests
{
    public static readonly Dictionary<uint, string> Monsters = new()
    {
        [3141] = "drone 3141", [3197] = "drone 3197", [2169] = "Turret f1", [3138] = "Turret f2",
        [3251] = "Player Chosen Fiend", [3252] = "Player Chosen Shock Trooper", [3254] = "Chosen Devastator Polymorph", [3255] = "3255",
        [3253] = "Chosen Emissary", [3256] = "Emissary Assistant", [3257] = "Emissary Quartermaster",
    };

    public static readonly Dictionary<uint, string> Ids = new()
    {
        [143822] = "item Heavy Support", [143823] = "item Light Support", [143824] = "item Machine Support", [143911] = "item Shield Drone",
        [41965] = "ability 41965", [41966] = "ability Heavy Support", [41967] = "ability Light Support", [41968] = "ability Machine Support", [41969] = "ability 41969",
        [42015] = "ability Shield Drone", [34887] = "ability 34887", [34888] = "ability 34888", [34890] = "ability 34890",
        [37301] = "ability 37301", [37302] = "ability 37302", [37303] = "ability 37303", [37304] = "ability 37304", [35480] = "ability 35480",
        [81316] = "item 81316", [81317] = "item 81317", [81318] = "item 81318", [140759] = "item 140759", [143119] = "item 143119",
        [141899] = "chassis 141899", [142150] = "chassis 142150",
    };

    [Fact]
    public void Search_Open_Ids()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var sb = new StringBuilder("# SDB value search (generated)\n\n");
        var tables = AuditSdb.AllTables().ToList();
        sb.Append($"tables: {tables.Count}; first: {(tables.Count > 0 ? tables[0].GetType().FullName + " rows " + ((tables[0].GetType().GetProperty("Rows")?.GetValue(tables[0]) ?? tables[0].GetType().GetField("Rows")?.GetValue(tables[0]))?.GetType().FullName ?? "?") : "-")}\n\n");
        var monsterCol = new Regex("monster|npc|spawn|creature|mob|character", RegexOptions.IgnoreCase);
        foreach (var t in tables)
        {
            var tname = AuditSdb.MemberString(t, "Name");
            if (tname.StartsWith("dblocalization", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cols = AuditSdb.ColumnNames(t);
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

                    string? what = Ids.TryGetValue(v, out var a) && !cols[i].Equals("id", StringComparison.OrdinalIgnoreCase) ? a
                        : Monsters.TryGetValue(v, out var mo) && monsterCol.IsMatch(cols[i]) ? mo : null;
                    if (what == null || hits++ > 40)
                    {
                        continue;
                    }

                    var ctx = string.Join(", ", Enumerable.Range(0, cols.Count).Select(j => $"{cols[j]}={row[j]}").Take(14));
                    sb.Append($"- {tname}.{cols[i]} = {v} ({what}) — {ctx}\n");
                }
            }
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_sdb_value_search.txt"), sb.ToString());
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FauFau.Formats;

namespace PIN.Tests.Audit;

/// <summary>
/// Shared loader for the real retail clientdb.sd2 used by the ability/item audit harness.
/// Loads once per test process and also initialises SDBInterface / CustomDBInterface.
/// </summary>
public static class AuditSdb
{
    public const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
    private static readonly object _lock = new();
    private static StaticDB? _raw;
    private static Dictionary<uint, string>? _loc;

    public static bool Available => File.Exists(SdbPath);

    public static StaticDB Raw
    {
        get
        {
            lock (_lock)
            {
                if (_raw == null)
                {
                    var sdb = new StaticDB();
                    sdb.Read(SdbPath);
                    GameServer.StaticDB.SDBInterface.Init(sdb);
                    _raw = sdb;
                }

                return _raw;
            }
        }
    }

    public static Dictionary<uint, string> Loc
    {
        get
        {
            lock (_lock)
            {
                if (_loc == null)
                {
                    _loc = new Dictionary<uint, string>();
                    var t = Raw.GetTableByName("dblocalization::LocalizedText");
                    var idIdx = t.GetColumnIndexByName("id");
                    var engIdx = t.GetColumnIndexByName("english");
                    foreach (var row in t.Rows)
                    {
                        _loc[Convert.ToUInt32(row[idIdx])] = row[engIdx]?.ToString()?.Replace("\0", string.Empty).Trim() ?? string.Empty;
                    }
                }

                return _loc;
            }
        }
    }

    public static T[] Load<T>(string table)
        where T : class, new()
    {
        var loader = new GameServer.StaticDB.StaticDBLoader(Raw);
        var m = typeof(GameServer.StaticDB.StaticDBLoader).GetMethod("LoadStaticDB", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return (T[])m.MakeGenericMethod(typeof(T)).Invoke(loader, [table])!;
    }

    public static Dictionary<uint, T> SdbDict<T>(string fieldName)
    {
        _ = Raw;
        var f = typeof(GameServer.StaticDB.SDBInterface).GetField(fieldName, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        return (Dictionary<uint, T>)f.GetValue(null)!;
    }

    public static string ItemName(uint sdbId)
    {
        var ri = GameServer.StaticDB.SDBInterface.GetRootItem(sdbId);
        return ri == null ? $"<no RootItem {sdbId}>" : Text(ri.NameId);
    }

    public static string AbilityName(uint abilityId)
    {
        var a = GameServer.StaticDB.SDBInterface.GetAbilityData(abilityId);
        return a == null ? string.Empty : Text(a.LocalizedNameId);
    }

    public static string Text(uint locId) => locId != 0 && Loc.TryGetValue(locId, out var s) ? s : string.Empty;

    public static List<Dictionary<string, object?>> Rows(string table)
    {
        var t = Raw.GetTableByName(table);
        var list = new List<Dictionary<string, object?>>();
        if (t == null)
        {
            return list;
        }

        var cols = ColumnNames(t);
        foreach (var row in t.Rows)
        {
            var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < cols.Count; i++)
            {
                d[cols[i]] = row[i];
            }

            list.Add(d);
        }

        return list;
    }

    public static IEnumerable<string> Columns(string table)
    {
        var t = Raw.GetTableByName(table);
        return t == null ? Array.Empty<string>() : ColumnNames(t);
    }

    public static string MemberString(object o, string name)
    {
        var tp = o.GetType();
        var p = tp.GetProperty(name);
        if (p != null)
        {
            return p.GetValue(o)?.ToString() ?? string.Empty;
        }

        var f = tp.GetField(name);
        return f?.GetValue(o)?.ToString() ?? string.Empty;
    }

    public static List<string> ColumnNames(object table)
    {
        var colsObj = table.GetType().GetProperty("Columns")?.GetValue(table) ?? table.GetType().GetField("Columns")?.GetValue(table);
        var names = new List<string>();
        if (colsObj is System.Collections.IEnumerable e)
        {
            foreach (var c in e)
            {
                var n = MemberString(c, "Name");
                names.Add(string.IsNullOrEmpty(n) ? $"col_{MemberString(c, "Id")}" : n);
            }
        }

        return names;
    }

    private static Dictionary<uint, string>? _nameByHash;

    /// <summary>
    /// AUDIT pass 8: SDB table and column names are FauFau FFnv32 hashes; this resolves them with the community name list
    /// (research/sdb_names.txt, themeldingwars/Documentation) plus every "db::Table" name used by the loaders.
    /// </summary>
    public static string HashName(uint hash)
    {
        if (_nameByHash == null)
        {
            var map = new Dictionary<uint, string>();
            var root = Path.GetDirectoryName(OutDir)!;
            var names = new List<string>();
            var list = Path.Combine(root, "sdb_names.txt");
            if (File.Exists(list))
            {
                names.AddRange(File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0));
            }

            var loader = Path.Combine(Path.GetDirectoryName(root)!, "UdpHosts", "GameServer", "StaticDB", "Loaders", "StaticDBLoader.cs");
            if (File.Exists(loader))
            {
                names.AddRange(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(loader), "\"([a-z]+::[A-Za-z0-9_]+)\"").Select(m => m.Groups[1].Value));
            }

            foreach (var n in names.Distinct())
            {
                map.TryAdd(FauFau.Util.Checksum.FFnv32(n), n);
            }

            _nameByHash = map;
        }

        return _nameByHash.TryGetValue(hash, out var s) ? s : $"#{hash}";
    }

    public static string TableName(object table) => uint.TryParse(MemberString(table, "Id"), out var h) ? HashName(h) : string.Empty;

    public static List<string> ResolvedColumnNames(object table) =>
        ColumnNames(table).Select(c => c.StartsWith("col_") && uint.TryParse(c[4..], out var h) ? HashName(h) : c).ToList();

    public static IEnumerable<object> AllTables()
    {
        var tp = Raw.GetType();
        var v = tp.GetProperty("Tables")?.GetValue(Raw) ?? tp.GetField("Tables")?.GetValue(Raw);
        if (v is System.Collections.IEnumerable e)
        {
            foreach (var t in e)
            {
                yield return t;
            }
        }
    }

    public static uint U(Dictionary<string, object?> r, string col)
    {
        if (!r.TryGetValue(col, out var v) || v == null)
        {
            return 0;
        }

        try
        {
            return Convert.ToUInt32(v);
        }
        catch
        {
            return 0;
        }
    }

    public static float F(Dictionary<string, object?> r, string col)
    {
        if (!r.TryGetValue(col, out var v) || v == null)
        {
            return 0;
        }

        try
        {
            return Convert.ToSingle(v);
        }
        catch
        {
            return 0;
        }
    }

    public static string OutDir
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "PIN.sln")))
            {
                dir = Path.GetDirectoryName(dir);
            }

            var outDir = Path.Combine(dir ?? ".", "research", "audit");
            Directory.CreateDirectory(outDir);
            return outDir;
        }
    }
}

using System.IO;
using System.Linq;
using GameServer.StaticDB;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>AUDIT: lists record properties that match no column of their SDB table (they silently stay 0/null).</summary>
[Collection("StaticDB")]
public class UnmappedColumnsTests
{
    [Fact]
    public void Report_Unmapped_Sdb_Columns()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw; // runs SDBInterface.Init (all tables)
        var lines = StaticDBLoader.UnmappedColumns.Keys.OrderBy(k => k).ToList();
        var camel = StaticDBLoader.CamelCaseMappedColumns.Keys.OrderBy(k => k).ToList();
        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_unmapped_sdb_columns.txt"),
            lines.Prepend($"# {lines.Count} record properties without a matching SDB column")
                 .Append($"# {camel.Count} properties only matched by the camelCase fallback (were always 0/null before)")
                 .Concat(camel));
    }
}

using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace PIN.Tests.Audit;

[Collection("StaticDB")]
public class AuditSchemaDumpTests
{
    [Fact]
    public void DumpRelevantTableSchemas()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var sb = new StringBuilder();
        var colProps = typeof(FauFau.Formats.StaticDB).Assembly.GetTypes().Where(t => t.FullName!.Contains("StaticDB")).Select(t => t.FullName + ": " + string.Join(",", t.GetProperties().Select(p => p.Name)) + " | " + string.Join(",", t.GetFields().Select(f => f.Name)));
        foreach (var l in colProps)
        {
            sb.AppendLine(l);
        }

        foreach (var t in AuditSdb.AllTables())
        {
            var name = AuditSdb.MemberString(t, "Name");
            if (name.StartsWith("dbitems::") || name.StartsWith("dbcharacter::") || name.StartsWith("apt::Ability") || name.StartsWith("apt::StatusEffect") || name.StartsWith("apt::Projectile")
                || name.Contains("Projectile") || name.Contains("Consumable") || name.Contains("Deployable") || name.Contains("Vehicle") || name.Contains("Perk") || name.Contains("Certificate"))
            {
                var rows = (t.GetType().GetProperty("Rows")?.GetValue(t) ?? t.GetType().GetField("Rows")?.GetValue(t)) as System.Collections.ICollection;
                sb.AppendLine($"{name} rows={rows?.Count}: {string.Join(", ", AuditSdb.ColumnNames(t))}");
            }
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_schema_dump.txt"), sb.ToString());
    }
}

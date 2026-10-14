using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

[Collection("StaticDB")]
public class AttributeDumpTests
{
    [Fact]
    public void Dump_Attribute_Definitions()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var defs = AuditSdb.SdbDict<AttributeDefinition>("_attributeDefinition");
        var sb = new StringBuilder();
        foreach (var d in defs.Values.OrderBy(d => d.Id))
        {
            sb.AppendLine($"{d.Id}\t{d.Name?.Trim('\0', ' ')}\t{System.Text.Json.JsonSerializer.Serialize(d)}");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_attributes.tsv"), sb.ToString());
    }
}

[Collection("StaticDB")]
public class AbilityNameDumpTests
{
    [Fact]
    public void Dump_Ability_Names()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var defs = AuditSdb.SdbDict<GameServer.StaticDB.Records.apt.AbilityData>("_abilityData");
        var sb = new StringBuilder();
        foreach (var d in defs.Values.OrderBy(d => d.Id))
        {
            var first = GameServer.StaticDB.SDBInterface.GetBaseCommandDef(d.Chain);
            sb.AppendLine($"{d.Id}\t{AuditSdb.Text(d.LocalizedNameId).Replace('\t', ' ')}\t{(first != null ? ((GameServer.Systems.Aptitude.CommandType)first.Subtype).ToString() : "-")}\t{AuditSdb.Text(d.LocalizedDescriptionId).Replace('\n', ' ').Replace('\t', ' ')}");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_abilities.tsv"), sb.ToString());
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FauFau.Formats;
using GameServer.StaticDB.Records.dbitems;
using GameServer.StaticDB.Records.dblocalization;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Fabrication;

/// <summary>
/// Works out why three quarters of the client's item names do not resolve: whether the strings
/// are genuinely absent from the shipped DB, or whether we are reading the table wrong.
/// </summary>
[Collection("StaticDB")]
public class LocalizationCoverageTests
{
    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";

    private readonly ITestOutputHelper _output;

    public LocalizationCoverageTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void ReportLocalizationCoverage()
    {
        if (!File.Exists(SdbPath))
        {
            _output.WriteLine("SDB not found at: " + SdbPath);
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);

        var table = sdb.GetTableByName("dblocalization::LocalizedText");
        _output.WriteLine("LocalizedText raw rows: " + table.Rows.Count + ", columns: " + table.Columns.Count);

        var column = table.Columns[0];
        _output.WriteLine("Column members: " + string.Join(",", column.GetType().GetProperties().Select(m => m.Name)
            .Concat(column.GetType().GetFields().Select(m => m.Name))));
        for (var c = 0; c < table.Columns.Count; c++)
        {
            var col = table.Columns[c];
            var values = col.GetType().GetFields().Select(f => f.Name + "=" + f.GetValue(col))
                .Concat(col.GetType().GetProperties().Where(pr => pr.GetIndexParameters().Length == 0).Select(pr => pr.Name + "=" + pr.GetValue(col)));
            _output.WriteLine("  col[" + c + "] " + string.Join(" ", values));
        }

        for (var r = 0; r < 3 && r < table.Rows.Count; r++)
        {
            _output.WriteLine("  row[" + r + "] " + string.Join(" | ", Enumerable.Range(0, table.Columns.Count).Select(c => table.Rows[r][c])));
        }

        var rows = SdbTableLoader.Load<LocalizedText>(sdb, "dblocalization::LocalizedText");
        var ids = rows.Select(r => r.Id).ToHashSet();
        _output.WriteLine("distinct ids: " + ids.Count + " min=" + ids.Min() + " max=" + ids.Max());
        _output.WriteLine("ids in 150000..160000: " + ids.Count(i => i >= 150000 && i < 160000));
        _output.WriteLine("ids in 165000..175000: " + ids.Count(i => i >= 165000 && i < 175000));
        foreach (var probe in new uint[] { 153717, 153727, 73673, 169219, 39574 })
        {
            _output.WriteLine("  loc id " + probe + " present=" + ids.Contains(probe));
        }

        // Are the missing names maybe carried by another table keyed the same way?
        foreach (var candidate in new[]
                 {
                     "dblocalization::UITextMap", "dblocalization::CleanStringLookup",
                     "dblocalization::NameGeneratorWords", "dblocalization::NameGeneratorOrderMap",
                     "dbitems::AutogenGroup", "dbitems::Autogen_Group", "dbitems::ItemAutogenGroup",
                     "dbitems::Weapons", "dbitems::AbilityModule", "dbitems::ItemNames",
                 })
        {
            try
            {
                var t = sdb.GetTableByName(candidate);
                _output.WriteLine("  table " + candidate + " -> " + (t == null ? "null" : t.Rows.Count + " rows / " + t.Columns.Count + " cols"));
            }
            catch (Exception)
            {
                _output.WriteLine("  table " + candidate + " -> absent");
            }
        }

        // How many RootItems that a blueprint points at carry an AutogenGroupId? Those are named
        // procedurally by the client rather than by a fixed string.
        var rootItems = SdbTableLoader.Load<RootItem>(sdb, "dbitems::RootItem")
            .GroupBy(r => r.SdbId)
            .ToDictionary(g => g.Key, g => g.First());
        var unnamed = rootItems.Values.Where(r => !ids.Contains(r.NameId)).ToList();
        _output.WriteLine("RootItems: " + rootItems.Count + ", with an unresolvable NameId: " + unnamed.Count);
        _output.WriteLine("  of those, with an AutogenGroupId: " + unnamed.Count(r => r.AutogenGroupId != 0));
        _output.WriteLine("  of those, NameId == 0: " + unnamed.Count(r => r.NameId == 0));
        _output.WriteLine("  of those, ApprovalState breakdown: " + string.Join(", ",
            unnamed.GroupBy(r => r.ApprovalState).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())));
        _output.WriteLine("  named items ApprovalState breakdown: " + string.Join(", ",
            rootItems.Values.Where(r => ids.Contains(r.NameId)).GroupBy(r => r.ApprovalState).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())));

        // The decisive question: what kind of item do the blueprints we had to drop point at?
        var blueprints = SdbTableLoader.Load<Blueprints>(sdb, "dbitems::Blueprints");
        var blueprintItems = SdbTableLoader.Load<Blueprint_Items>(sdb, "dbitems::Blueprint_Items");
        var declaredOutput = blueprintItems.Where(b => b.IsOutput != 0)
            .GroupBy(b => b.BlueprintId)
            .ToDictionary(g => g.Key, g => g.First().ItemType);

        byte[] printable = [1, 2, 3, 4];
        var dropped = new List<RootItem>();
        var droppedMissingItem = 0;
        foreach (var bp in blueprints.Where(b => printable.Contains(b.BlueprintType)))
        {
            var outId = bp.MainOutputItemId;
            if (rootItems.TryGetValue(outId, out var direct) && ids.Contains(direct.NameId))
            {
                continue;
            }

            if (declaredOutput.TryGetValue(bp.Id, out var declared))
            {
                outId = declared;
            }

            if (!rootItems.TryGetValue(outId, out var item))
            {
                droppedMissingItem++;
                continue;
            }

            if (ids.Contains(item.NameId))
            {
                continue;
            }

            dropped.Add(item);
        }

        _output.WriteLine("dropped blueprints: " + (dropped.Count + droppedMissingItem)
            + " (output item not in RootItem at all: " + droppedMissingItem + ")");
        _output.WriteLine("  ApprovalState of their output items: " + string.Join(", ",
            dropped.GroupBy(r => r.ApprovalState).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())));
        _output.WriteLine("  ItemType of their output items: " + string.Join(", ",
            dropped.GroupBy(r => r.Type).OrderByDescending(g => g.Count()).Take(8).Select(g => g.Key + "=" + g.Count())));
        _output.WriteLine("  with an AutogenGroupId: " + dropped.Count(r => r.AutogenGroupId != 0));
        _output.WriteLine("  IsReferenced=0: " + dropped.Count(r => r.IsReferenced == 0));

        // Some blueprints produce a RESOURCE, not an item: the output is declared in
        // Blueprint_Resources with IsOutput set. Refining and blending work exactly that way.
        var blueprintResources = SdbTableLoader.Load<Blueprint_Resources>(sdb, "dbitems::Blueprint_Resources");
        var resourceOutput = blueprintResources.Where(b => b.IsOutput != 0)
            .GroupBy(b => b.BlueprintId)
            .ToDictionary(g => g.Key, g => g.First().ItemType);
        var resourceTypes = SdbTableLoader.Load<Resource_Types>(sdb, "dbitems::Resource_Types")
            .GroupBy(r => r.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var recoverable = 0;
        foreach (var bp in blueprints.Where(b => printable.Contains(b.BlueprintType)))
        {
            if (rootItems.TryGetValue(bp.MainOutputItemId, out var direct) && ids.Contains(direct.NameId))
            {
                continue;
            }

            if (resourceOutput.TryGetValue(bp.Id, out var rt)
                && resourceTypes.TryGetValue(rt, out var type)
                && ids.Contains(type.LocalizedNameId))
            {
                recoverable++;
            }
        }

        _output.WriteLine("dropped blueprints recoverable through a RESOURCE output: " + recoverable);

        foreach (var type in new byte[] { 5, 6 })
        {
            var ofType = blueprints.Where(b => b.BlueprintType == type).ToList();
            var named = ofType.Count(b => resourceOutput.TryGetValue(b.Id, out var rt)
                                          && resourceTypes.TryGetValue(rt, out var t)
                                          && ids.Contains(t.LocalizedNameId));
            _output.WriteLine("  Blueprint_Types " + type + ": " + ofType.Count + " rows, " + named + " with a named resource output");
        }

        Assert.NotEmpty(ids);
    }
}

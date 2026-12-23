using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FauFau.Formats;
using GameServer.StaticDB.Records.dbitems;
using GameServer.StaticDB.Records.dblocalization;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Fabrication;

/// <summary>
/// Resolves the REAL retail identity (dbitems::RootItem, name via dblocalization::LocalizedText)
/// of every SDB item id that ClassicCraftingEngine.VariantRegistry uses for its 15 "classic 0.7/0.8"
/// resource variants. Several of these ids were found (22/09) to collide with real retail (1.7)
/// ore/mineral items already used by ResourceVeinService/Thumper - 8 of the 15 were confirmed and
/// their displayed Name corrected to match. The remaining 7 (86669, 86672, 86673, 86675, 86676,
/// 86677, 86678) had no confirming evidence anywhere in this repo's research/ dumps beyond bare
/// ingredient-group membership for one of them - this test settles the question directly against
/// the real client database instead of guessing. See claude project doc
/// thumper-resource-verification.md for the full history.
///
/// Writes research/CLASSIC_VARIANT_ROOTITEM_IDENTITY_CHECK.md.
/// </summary>
[Collection("StaticDB")]
public class ClassicVariantIdentityCheckTests
{
    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";

    private readonly ITestOutputHelper _output;

    public ClassicVariantIdentityCheckTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Id -&gt; the ClassicCraftingEngine variant name currently assigned to it, so the report shows
    /// what we're comparing the real item against. Kept in sync with ClassicCraftingEngine.VariantRegistry.
    /// </summary>
    private static readonly Dictionary<uint, string> ClassicVariantNames = new()
    {
        { 30404, "Ceramic Insulators (corrected 22/09 to \"Useless Dirt\")" },
        { 86668, "Ceramic Dielectrics (corrected 22/09 to \"Iron Ore\")" },
        { 86670, "Ceramic Composites (corrected 22/09 to \"Tungsten Ore\")" },
        { 86671, "Electroactive Polymers (corrected 22/09 to \"Titanium Ore\")" },
        { 86674, "Conductive Polymers (corrected 22/09 to \"Uranium Ore\")" },
        { 86621, "Hi-Strength Polymers (corrected 22/09 to \"Dark Crystite\")" },
        { 82628, "Computational Metals (corrected 22/09 to \"Melded Crystite\")" },
        { 86669, "Conductive Metals (NOT YET corrected - identity unknown before this test)" },
        { 86672, "Hi-Tensile Metals (NOT YET corrected - identity unknown before this test)" },
        { 86673, "Electroactive Carbon (NOT YET corrected - identity unknown before this test)" },
        { 86675, "Energized Carbon (NOT YET corrected - identity unknown before this test)" },
        { 86676, "Carbon Composites (NOT YET corrected - identity unknown before this test)" },
        { 86677, "Bio-Organic Smartgels (NOT YET corrected - identity unknown before this test)" },
        { 86678, "Bioactive Compounds (NOT YET corrected - identity unknown before this test)" },
        { 86679, "Bio-Organic Stintergels (corrected 22/09 to \"Chitin Fibers\")" },
    };

    [Fact]
    public void CheckClassicVariantRootItemIdentities()
    {
        if (!File.Exists(SdbPath))
        {
            _output.WriteLine("SDB not found at: " + SdbPath);
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);

        var loc = SdbTableLoader.Load<LocalizedText>(sdb, "dblocalization::LocalizedText")
            .GroupBy(l => l.Id)
            .ToDictionary(g => g.Key, g => g.First().English?.Trim() ?? string.Empty);
        string L(uint id) => loc.TryGetValue(id, out var v) && !string.IsNullOrWhiteSpace(v) ? v : "(loc#" + id + ")";

        var rootItems = SdbTableLoader.Load<RootItem>(sdb, "dbitems::RootItem")
            .GroupBy(r => r.SdbId)
            .ToDictionary(g => g.Key, g => g.First());

        var sb = new StringBuilder();
        sb.AppendLine("# Classic variant RootItem identity check (generated 22/09)");
        sb.AppendLine();
        sb.AppendLine("Resolves the real dbitems::RootItem record for every SDB item id used by");
        sb.AppendLine("ClassicCraftingEngine.VariantRegistry, so the 7 ids that had no prior evidence in");
        sb.AppendLine("this repo (86669, 86672, 86673, 86675, 86676, 86677, 86678) can be named correctly");
        sb.AppendLine("instead of left as fictional 0.7/0.8 names on top of an unknown real item.");
        sb.AppendLine();
        sb.AppendLine("| Id | Classic variant (current) | Real RootItem name | Type | ItemSubtype | StackSize | Level | Quality | TierId | CraftingTypeId |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");

        foreach (var kv in ClassicVariantNames.OrderBy(k => k.Key))
        {
            var id = kv.Key;
            if (rootItems.TryGetValue(id, out var item))
            {
                var realName = L(item.NameId);
                sb.AppendLine("| " + id + " | " + kv.Value + " | " + realName + " | " + item.Type + " | " + item.ItemSubtype
                    + " | " + item.StackSize + " | " + item.Level + " | " + item.Quality + " | " + item.TierId
                    + " | " + item.CraftingTypeId + " |");
                _output.WriteLine($"  {id}: real name = \"{realName}\" (currently: {kv.Value})");
            }
            else
            {
                sb.AppendLine("| " + id + " | " + kv.Value + " | **NO RootItem ROW FOUND FOR THIS ID** | - | - | - | - | - | - | - |");
                _output.WriteLine($"  {id}: NO RootItem row found");
            }
        }

        var outDir = Path.Combine(FindSolutionRoot(), "research");
        Directory.CreateDirectory(outDir);
        var outPath = Path.Combine(outDir, "CLASSIC_VARIANT_ROOTITEM_IDENTITY_CHECK.md");
        File.WriteAllText(outPath, sb.ToString());
        _output.WriteLine("Wrote " + outPath);

        Assert.NotEmpty(rootItems);
    }

    private static string FindSolutionRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "PIN.sln")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return global::PIN.Tests.RepoPaths.Root;
    }
}

using System;
using System.IO;
using Xunit;

namespace PIN.Tests.Compatibility;

public class ClassicCraftingDossierTests
{
    [Fact]
    public void ClassicCraftingDossier_ExistsAndContainsCoreSections()
    {
        var dossierPath = Path.Combine(FindSolutionRoot(), "research", "FIREFALL_CLASSIC_2013_CRAFTING_DOSSIER.md");
        Assert.True(File.Exists(dossierPath), $"Dossier must exist at {dossierPath}");

        var content = File.ReadAllText(dossierPath);

        // Verify 4-era timeline
        Assert.Contains("Gen A: Classic Dynamic", content);
        Assert.Contains("Gen B: Property Overhaul", content);
        Assert.Contains("Gen C: Discrete Tier System", content);
        Assert.Contains("Gen D: Fixed Recipes & Tinkering", content);

        // Verify 5 resource families
        Assert.Contains("Ceramics", content);
        Assert.Contains("Polymers", content);
        Assert.Contains("Metals", content);
        Assert.Contains("Carbons", content);
        Assert.Contains("Biomaterials", content);

        // Verify 15 resource variants
        string[] variants =
        [
            "Ceramic Insulators", "Ceramic Dielectrics", "Ceramic Composites",
            "Electroactive Polymers", "Conductive Polymers", "Hi-Strength Polymers",
            "Computational Metals", "Conductive Metals", "Hi-Tensile Metals",
            "Electroactive Carbon", "Energized Carbon", "Carbon Composites",
            "Bio-Organic Smartgels", "Bioactive Compounds", "Bio-Organic Stintergels"
        ];

        foreach (var variant in variants)
        {
            Assert.Contains(variant, content);
        }

        // Verify constraints and Purity yield formula
        Assert.Contains("Power", content);
        Assert.Contains("Mass", content);
        Assert.Contains("Cores", content);
        Assert.Contains("Purity", content);
        Assert.Contains("0.50 + 0.50", content);

        // Verify Molecular Printer and DAG manufacturing
        Assert.Contains("Molecular Printer", content);
        Assert.Contains("Kinetic Booster II", content);
        Assert.Contains("Basic Leap Booster", content);
        Assert.Contains("Basic Power Cell", content);

        // Verify Durability and Thumper
        Assert.Contains("Repair Pool", content);
        Assert.Contains("Personal Thumper", content);
        Assert.Contains("Squad Thumper", content);
        Assert.Contains("Scan Hammer", content);
    }

    [Fact]
    public void ResearchIndices_IncludeClassicCraftingDossier()
    {
        var root = FindSolutionRoot();
        var coveragePath = Path.Combine(root, "research", "RESEARCH_COVERAGE_INDEX.md");
        var claimPath = Path.Combine(root, "research", "CLAIM_LEDGER.md");
        var reconPath = Path.Combine(root, "RESEARCH_FILE_RECONCILIATION.md");
        var knowledgePath = Path.Combine(root, "research", "FIREFALL_1_7_1962_KNOWLEDGE_INDEX.md");

        Assert.Contains("FIREFALL_CLASSIC_2013_CRAFTING_DOSSIER.md", File.ReadAllText(coveragePath));
        Assert.Contains("CLM-CRAFT-TIMELINE", File.ReadAllText(claimPath));
        Assert.Contains("CLM-CRAFT-2013-FAMILIES", File.ReadAllText(claimPath));
        Assert.Contains("CLM-CRAFT-2013-PURITY-YIELD", File.ReadAllText(claimPath));
        Assert.Contains("FIREFALL_CLASSIC_2013_CRAFTING_DOSSIER.md", File.ReadAllText(reconPath));
        Assert.Contains("FIREFALL_CLASSIC_2013_CRAFTING_DOSSIER.md", File.ReadAllText(knowledgePath));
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

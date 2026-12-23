using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Reconstruction;

public class Firefall08ReconstructionTests
{
    private static readonly string SolutionRoot = global::PIN.Tests.RepoPaths.Root;
    private readonly ITestOutputHelper _output;

    public Firefall08ReconstructionTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void VerifyRootProjectPlanExistsAndValid()
    {
        var projectPath = Path.Combine(SolutionRoot, "PROJECT.md");
        Assert.True(File.Exists(projectPath), "PROJECT.md must exist at repository root.");

        var content = File.ReadAllText(projectPath);
        Assert.Contains("Firefall v0.8 Reconstruction", content);
        Assert.Contains("M1", content);
        Assert.Contains("M2", content);
        Assert.Contains("M3", content);
        Assert.Contains("M4", content);
        Assert.Contains("M5", content);
    }

    [Fact]
    public void VerifySourcesAndPeAuditDocumentation()
    {
        var sourcesPath = Path.Combine(SolutionRoot, "research", "firefall", "0.8", "SOURCES.md");
        Assert.True(File.Exists(sourcesPath), "SOURCES.md must exist in research/firefall/0.8/.");

        var sourcesContent = File.ReadAllText(sourcesPath);
        Assert.Contains("dl.firefallthegame.com", sourcesContent);
        Assert.Contains("dl-production.firefallthegame.com", sourcesContent);
        Assert.Contains("download.com.vn", sourcesContent);
        Assert.Contains("4aa91add9728464ea88ebc2b8f1163669ace7e1954d2d18389201c1f6f82da96", sourcesContent);
        Assert.Contains("bc142719128d5efc56a56023f21d3f2dd993573e9e17515ce1d36552f72d0f95", sourcesContent);
        Assert.Contains("beta-1714", sourcesContent);
        Assert.Contains("1580r58507", sourcesContent);

        var auditPath = Path.Combine(SolutionRoot, "research", "firefall", "0.8", "PE_AUDIT.md");
        Assert.True(File.Exists(auditPath), "PE_AUDIT.md must exist in research/firefall/0.8/.");

        var auditContent = File.ReadAllText(auditPath);
        Assert.Contains("7B20BFEBEE3B0AF4C95AA469DB6DEB57", auditContent);
        Assert.Contains("1959BB07A79D224ED7AD4EB9172B18E5", auditContent);
    }

    [Fact]
    public void VerifyRawArtifactIntegrityAndHashes()
    {
        var dir = Path.Combine(SolutionRoot, "research", "firefall", "0.8");

        var installerPath = Path.Combine(dir, "FirefallInstaller_beta1667.exe");
        Assert.True(File.Exists(installerPath), "FirefallInstaller_beta1667.exe must exist.");
        Assert.Equal(17830272, new FileInfo(installerPath).Length);
        Assert.Equal("4aa91add9728464ea88ebc2b8f1163669ace7e1954d2d18389201c1f6f82da96", ComputeSha256(installerPath));

        var launcherPath = Path.Combine(dir, "FirefallLauncher_beta1725.exe");
        Assert.True(File.Exists(launcherPath), "FirefallLauncher_beta1725.exe must exist.");
        Assert.Equal(3603240, new FileInfo(launcherPath).Length);
        Assert.Equal("bc142719128d5efc56a56023f21d3f2dd993573e9e17515ce1d36552f72d0f95", ComputeSha256(launcherPath));

        var zipPath = Path.Combine(dir, "Ephemeral_Software_Collection_Firefall_2013-2015.zip");
        Assert.True(File.Exists(zipPath), "Ephemeral_Software_Collection_Firefall_2013-2015.zip must exist.");
        Assert.Equal(50658404, new FileInfo(zipPath).Length);
        Assert.Equal("91b2fc86e8557cdc6973562f040af2bf3ff3560edd43535d6e74c9065af568fa", ComputeSha256(zipPath));
    }

    [Fact]
    public void VerifyExtractedStaticDatabaseTables()
    {
        var extractedDir = Path.Combine(SolutionRoot, "research", "firefall", "0.8", "extracted");
        Assert.True(Directory.Exists(extractedDir), "extracted directory must exist.");

        // Blueprints
        var bpPath = Path.Combine(extractedDir, "dbitems_Blueprints.json");
        Assert.True(File.Exists(bpPath), "dbitems_Blueprints.json must exist.");
        using (var doc = JsonDocument.Parse(File.ReadAllText(bpPath)))
        {
            Assert.True(doc.RootElement.GetArrayLength() >= 9000, "dbitems_Blueprints must contain >= 9000 rows.");
        }

        // Recipes
        var recipePath = Path.Combine(extractedDir, "dbfabrication_Recipe.json");
        Assert.True(File.Exists(recipePath), "dbfabrication_Recipe.json must exist.");
        using (var doc = JsonDocument.Parse(File.ReadAllText(recipePath)))
        {
            Assert.True(doc.RootElement.GetArrayLength() >= 250, "dbfabrication_Recipe must contain >= 250 rows.");
        }

        // Dynamic 0.8 Blueprints
        var dynamicPath = Path.Combine(extractedDir, "dynamic_resource_blueprints_0.8.json");
        Assert.True(File.Exists(dynamicPath), "dynamic_resource_blueprints_0.8.json must exist.");
        using (var doc = JsonDocument.Parse(File.ReadAllText(dynamicPath)))
        {
            var prints = doc.RootElement.GetProperty("nanoprints");
            Assert.Equal(1348, prints.GetArrayLength());
        }

        // Blueprint analysis doc
        var docPath = Path.Combine(SolutionRoot, "research", "firefall", "0.8", "BLUEPRINT_FABRICATION_ANALYSIS.md");
        Assert.True(File.Exists(docPath), "BLUEPRINT_FABRICATION_ANALYSIS.md must exist.");
    }

    private static string ComputeSha256(string filePath)
    {
        using var sha256 = SHA256.Create();
        using var stream = File.OpenRead(filePath);
        var hash = sha256.ComputeHash(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

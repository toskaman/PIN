using System;
using System.IO;
using System.Numerics;
using GameServer.Physics.IniLoader;
using GameServer.Physics.PoseLoader;
using Serilog;
using Xunit;

namespace PIN.Tests.Physics;

public class PoseLoaderTests
{
    private readonly ILogger _logger = Log.ForContext<PoseLoaderTests>();

    [Fact]
    public void ParseVector3_WithTrailingNonNumericChar_ParsesCorrectly()
    {
        // Firefall client pose file 00454466.pose and 00189610.pose contain "2.1t"
        var vec = PoseUtil.ParseVector3("<0.0 1.95 2.1t>");
        Assert.Equal(0.0f, vec.X);
        Assert.Equal(1.95f, vec.Y);
        Assert.Equal(2.1f, vec.Z);
    }

    [Fact]
    public void ParseVector3_WithInlineComment_ParsesCorrectly()
    {
        // Firefall client pose file 00189626.pose contains inline comment
        var vec = PoseUtil.ParseVector3("<0.0 -1.763 3.5165>  ;From difference between hull center and HP_HullPivot");
        Assert.Equal(0.0f, vec.X);
        Assert.Equal(-1.763f, vec.Y);
        Assert.Equal(3.5165f, vec.Z);
    }

    [Theory]
    [InlineData("2.1t", 2.1f)]
    [InlineData("5.0t", 5.0f)]
    [InlineData("4.35.0", 4.35f)]
    [InlineData(".32", 0.32f)]
    [InlineData("-0.5", -0.5f)]
    [InlineData("-3.72887e-006", -3.72887e-006f)]
    public void TryParseFloat_LenientCases_Succeeds(string input, float expected)
    {
        var result = PoseUtil.TryParseFloat(input);
        Assert.NotNull(result);
        Assert.Equal(expected, result.Value, 5);
    }

    [Fact]
    public void TryParseFloat_EmptyOrInvalid_ReturnsNull()
    {
        Assert.Null(PoseUtil.TryParseFloat(string.Empty));
        Assert.Null(PoseUtil.TryParseFloat("   "));
        Assert.Null(PoseUtil.TryParseFloat(null));
        Assert.Null(PoseUtil.TryParseFloat("invalid"));
    }

    [Theory]
    [InlineData("10027", 10027)]
    [InlineData("10027t", 10027)]
    [InlineData("-42", -42)]
    public void TryParseInt_LenientCases_Succeeds(string input, int expected)
    {
        var result = PoseUtil.TryParseInt(input);
        Assert.NotNull(result);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void BeetlePose_With2_1t_LoadsSuccessfully()
    {
        const string iniContent = """
            [File]
            Version = "1"
            Type = "Pose"
            Name = "Beetle Pose File"

            [Shape-Head]
            Type = "Sphere"
            Flags = "HEADSHOT RAGDOLL_QUERY_ONLY"
            Material = "10027"
            Origin = "<0.0 1.95 2.1t>"
            Radius = "1.5"

            [Shape-Body]
            Type = "Sphere"
            Flags = ""
            Material = "10023"
            DamageMod = "1.0"
            Origin = "<0.0 -0.5 1.9>"
            Radius = "2.4"
            """;

        var tempPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempPath, iniContent);
            var ini = IniLoader.LoadFromFile(tempPath);
            var pose = PoseData.LoadFromIni(ini, _logger);

            Assert.Equal("Beetle Pose File", pose.Name);
            Assert.True(pose.Shapes.ContainsKey("Head"));
            Assert.True(pose.Shapes.ContainsKey("Body"));

            var head = Assert.IsType<PoseData.SphereShapeDef>(pose.Shapes["Head"]);
            Assert.Equal(new Vector3(0.0f, 1.95f, 2.1f), head.Origin);
            Assert.Equal(1.5f, head.Radius);
            Assert.True(head.Flags.Headshot);
            Assert.True(head.Flags.RagdollQueryOnly);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public void AllAssetDbPoseFiles_IfPresent_ParseWithoutException()
    {
        const string assetDbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\assetdb";
        if (!Directory.Exists(assetDbPath))
        {
            return;
        }

        var poseFiles = Directory.GetFiles(assetDbPath, "*.pose", SearchOption.AllDirectories);
        Assert.NotEmpty(poseFiles);

        foreach (var file in poseFiles)
        {
            var ini = IniLoader.LoadFromFile(file);
            var pose = PoseData.LoadFromIni(ini, _logger);
            Assert.NotNull(pose);
            Assert.NotNull(pose.Name);
            Assert.NotEmpty(pose.Shapes);
        }
    }

    [Fact]
    public void TestGroundHeightAtCopacabanaSpawn()
    {
        const string mapsPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\maps";
        const string assetDbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\assetdb";
        if (!Directory.Exists(mapsPath))
        {
            return;
        }

        using var pe = new GameServer.Physics.PhysicsEngine(new GameServer.Physics.PhysicsEngineSettings
        {
            ZoneId = 448,
            MapsPath = mapsPath,
            AssetDBPath = assetDbPath,
            LoadMapsCollision = false,
            ForceReload = false
        }, new GameServer.Systems.SystemEvents.EventBus(), null);

        var spawnPos = new Vector3(-380.0f, -428.0f, 428.5f);
        var ground = pe.GetGroundHeight(spawnPos, 0, probeUp: 50f, probeDown: 100f);
        Assert.True(ground.HasValue, $"Ground height not found at {spawnPos}");
        Assert.InRange(ground.Value, 428.0f, 429.0f);
    }
}

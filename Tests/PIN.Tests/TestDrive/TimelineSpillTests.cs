using System.IO;
using System.Text.Json.Nodes;
using GameServer.Systems.TestDrive;
using Xunit;

namespace PIN.Tests.TestDrive;

/// <summary>Round 31: payloads above the ring cap are kept on disk and stay recoverable in full.</summary>
public sealed class TimelineSpillTests
{
    [Fact]
    public void LargePayload_IsTruncatedInTheRing_AndKeptInFullOnDisk()
    {
        var big = new string('x', TimelineEntry.MaxDataChars * 3);
        var entry = new TimelineEntry { Kind = "test:spill", Data = new JsonObject { ["op"] = "inventory", ["rows"] = big } };

        var data = Assert.IsType<JsonObject>(entry.Data);
        Assert.Equal("inventory", (string?)data["op"]);
        Assert.True(data.ToJsonString().Length <= TimelineEntry.MaxDataChars);

        var full = (string?)data["full"];
        Assert.False(string.IsNullOrEmpty(full));
        Assert.True(File.Exists(full));
        var restored = Assert.IsType<JsonObject>(JsonNode.Parse(File.ReadAllText(full!)));
        Assert.Equal(big, (string?)restored["rows"]);
    }

    [Fact]
    public void SmallPayload_IsNotSpilled()
    {
        var entry = new TimelineEntry { Kind = "test:small", Data = new JsonObject { ["op"] = "x" } };
        Assert.Null(((JsonObject)entry.Data!)["full"]);
    }
}

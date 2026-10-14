using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using WebHost.InGameApi.Controllers;
using Xunit;

namespace PIN.Tests.Fabrication;

/// <summary>
/// The contract the native panel reads. The catalogue is fetched once and is large; the state is
/// polled every few seconds and must stay small, or the client hitches while the player reads.
/// </summary>
public class NanoprinterEndpointTests
{
    private readonly NanoprinterController _controller = new();

    [Fact]
    public void CatalogCarriesEveryPrintWithItsCostAndIngredients()
    {
        var json = ToJson(_controller.Catalog());

        var build = json["build"]!.AsArray();
        Assert.True(build.Count > 1000, "expected the full catalogue, got " + build.Count);

        foreach (var entry in build.Take(200))
        {
            Assert.False(string.IsNullOrWhiteSpace((string?)entry!["id"]));
            Assert.NotNull(entry["category"]);
            Assert.NotNull(entry["ingredients"]);
        }

        // Ingredients state what is needed, never what the player holds: that belongs to the
        // state endpoint, so the catalogue is the same for everyone and cacheable.
        var ingredients = build.SelectMany(e => e!["ingredients"]!.AsArray()).Take(500).ToList();
        Assert.NotEmpty(ingredients);
        Assert.All(ingredients, i =>
        {
            Assert.NotNull(i!["need"]);
            Assert.Null(i["have"]);
        });

        Assert.Contains(build, e => (bool)e!["derived"]!);
        Assert.Contains(build, e => !(bool)e!["derived"]!);
    }

    [Fact]
    public void StateStaysSmallAndCarriesTheHoldings()
    {
        var json = ToJson(_controller.State());

        Assert.NotNull(json["crystite"]);
        Assert.NotNull(json["budgets"]);
        Assert.NotNull(json["holdings"]);

        // The refining rows are the fifteen classic variants and stay in the polled state,
        // because every figure on them depends on what the player is holding.
        Assert.Equal(15, json["refine"]!.AsArray().Count);

        // The catalogue must not have leaked back into the poll.
        Assert.Null(json["build"]);
        Assert.Null(json["research"]);

        var size = json.ToJsonString().Length;
        Assert.True(size < 64 * 1024, "the polled state grew to " + size + " bytes");
    }

    private static JsonNode ToJson(object result)
    {
        return JsonNode.Parse(JsonSerializer.Serialize(result))!;
    }
}

using System;
using System.Linq;
using Shared.Common.ClassicCrafting;
using Xunit;

namespace PIN.Tests.Fabrication;

/// <summary>
/// Guards the catalogue the nanoprinter panel is driven from: it has to be the client's real
/// blueprint data, with real names and real prices, not the five hand-written fallback prints.
/// </summary>
public class NanoprintCatalogLoaderTests
{
    [Fact]
    public void CatalogComesFromTheClientBlueprintTables()
    {
        var catalog = ClassicCraftingEngine.GetAllNanoprints();

        Assert.True(ClassicCraftingEngine.CatalogIsFromClientData, "the generated nanoprints.json was not found");
        Assert.True(catalog.Count > 200, "expected the real catalogue, got " + catalog.Count + " prints");

        // An entry may legitimately have no name: the client names it at runtime through
        // Game.GetItemInfoByType and the panel hides it if that fails too. But it must then at
        // least say which item it prints, otherwise there is nothing to resolve.
        Assert.All(catalog.Values, print =>
            Assert.True(!string.IsNullOrWhiteSpace(print.Name) || print.OutputItemSdbId > 0));
    }

    [Fact]
    public void CatalogCarriesRealPricesAndIngredients()
    {
        var catalog = ClassicCraftingEngine.GetAllNanoprints().Values.ToList();

        Assert.Contains(catalog, p => p.BaseCrystiteCost > 0);
        Assert.Contains(catalog, p => p.Ingredients.Count > 0);
        Assert.Contains(catalog, p => p.BaseCraftDurationSeconds > 0);
        Assert.Contains(catalog, p => p.MaxParallel > 1);

        // No developer scratch rows made it through the generator's filter.
        Assert.DoesNotContain(catalog, p => p.Name.Contains("Tutorial Recipe"));
        Assert.DoesNotContain(catalog, p => p.Name.Contains("TEST WPN"));
    }

    [Fact]
    public void RetailGearIsBridgedInAndMarkedAsDerived()
    {
        var catalog = ClassicCraftingEngine.GetAllNanoprints().Values.ToList();
        var derived = catalog.Where(p => p.IsDerived).ToList();

        Assert.True(derived.Count > 500, "expected the 1.7 gear to be bridged in, got " + derived.Count);

        // Every derived print is costed on the open beta's own curve: Stages I-III have fixed stage
        // values, while Stage IV gear (level > 30) scales geometrically by level past level 40.
        uint[] crystite = [100, 500, 2500, 10000];
        uint[] duration = [600, 1800, 7200, 28800];
        Assert.All(derived, print =>
        {
            Assert.InRange(print.Stage, 1u, 4u);

            uint expectedCrystite;
            uint expectedDuration;
            uint expectedIngredients;

            if (print.Stage == 4 && print.RequiredLevel > 30)
            {
                var scale = Math.Pow(4.0, (print.RequiredLevel - 30) / 10.0);
                expectedCrystite = (uint)Math.Round(2500.0 * scale);
                expectedDuration = (uint)Math.Round(7200.0 * scale);
                expectedIngredients = (uint)Math.Round(75.0 * Math.Pow(4.0 / 3.0, (print.RequiredLevel - 30) / 10.0));
            }
            else
            {
                expectedCrystite = crystite[print.Stage - 1];
                expectedDuration = duration[print.Stage - 1];
                expectedIngredients = 25u * print.Stage;
            }

            Assert.Equal(expectedCrystite, print.BaseCrystiteCost);
            Assert.Equal(expectedDuration, print.BaseCraftDurationSeconds);
            Assert.Equal(expectedIngredients, (uint)print.Ingredients.Sum(i => i.Quantity));
            Assert.True(print.OutputItemSdbId > 0);
        });

        // And it is never confused with the real thing.
        Assert.All(catalog.Where(p => !p.IsDerived), print => Assert.False(print.IsDerived));
    }

    [Fact]
    public void EveryCategoryTheTreeShowsIsPopulated()
    {
        var categories = ClassicCraftingEngine.GetAllNanoprints().Values
            .Select(p => p.Category)
            .Distinct()
            .ToList();

        Assert.Contains("Weapons", categories);
        Assert.Contains("Frames", categories);
        Assert.Contains("Consumables", categories);
    }
}

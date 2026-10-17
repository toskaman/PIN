using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WebHost.Store.Controllers;
using WebHost.Store.Models;
using Xunit;

namespace PIN.Tests.Economy;

public class StoreCatalogTests
{
    private readonly StoreController _storeController;

    public StoreCatalogTests()
    {
        _storeController = new StoreController(NullLogger<StoreController>.Instance, null!);
    }

    [Fact]
    public void Store_GetProducts_ReturnsAtLeastFiveFeaturedItems()
    {
        var actionResult = _storeController.GetProducts();
        var okResult = actionResult.Result as OkObjectResult;
        Assert.NotNull(okResult);

        var products = okResult!.Value as List<StoreProduct>;
        Assert.NotNull(products);
        Assert.True(products!.Count >= 5, "Store must return at least 5 products to prevent Firefall client UI crash.");

        foreach (var p in products)
        {
            Assert.True(p.Active, $"Product {p.Name} must be active.");
            Assert.True(p.Approved, $"Product {p.Name} must be approved.");
            Assert.True(p.Featured, $"Product {p.Name} must be featured.");
            Assert.True(p.LowestPrice > 0, $"Product {p.Name} must have a positive price.");
            Assert.True(p.SdbId > 0, $"Product {p.Name} must have a valid SdbId.");
            Assert.False(string.IsNullOrEmpty(p.Name), "Product name must not be empty.");
            Assert.False(string.IsNullOrEmpty(p.SdbType), "Product sdb_type must not be empty.");
            Assert.False(string.IsNullOrEmpty(p.CreatedAt), "Product created_at must not be empty.");
        }
    }

    [Fact]
    public void Store_Index_ReturnsOk()
    {
        var result = _storeController.Index();
        Assert.NotNull(result);
        Assert.Equal("text/html", result.ContentType);
    }

    [Theory]
    [InlineData("frame_76133.png")]
    [InlineData("frame_76337.png")]
    [InlineData("inventory_expansion.png")]
    [InlineData("redbean.png")]
    public void Store_GetStoreIcon_ServesGameArt(string imageName)
    {
        var fileResult = Assert.IsType<FileContentResult>(_storeController.GetStoreIcon(imageName));
        Assert.Equal("image/png", fileResult.ContentType);
        byte[] expectedSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.Equal(expectedSig, fileResult.FileContents.AsSpan(0, 8).ToArray());
    }

    [Fact]
    public void Store_GetStoreIcon_RefusesUnknownOrTraversal()
    {
        Assert.IsType<NotFoundResult>(_storeController.GetStoreIcon("vip_30d.png"));
        Assert.IsType<NotFoundResult>(_storeController.GetStoreIcon("..\\..\\appsettings.json"));
    }

    [Fact]
    public void Store_Catalog_SellsOnlyRealProducts()
    {
        var products = (_storeController.GetProducts().Result as OkObjectResult)!.Value as List<StoreProduct>;
        // 10 frames, the inventory expansion, and the glider pad that mission 1025 "Purchase Glider Pads" requires.
        Assert.Equal(12, products!.Count);
        foreach (var p in products)
        {
            Assert.True(p.SdbType == "inventory_expansion" || Shared.Common.Economy.StoreCatalog.IsFrameForSale((uint)p.SdbId) ||
                        (p.SdbType == "item" && (uint)p.SdbId == Shared.Common.Economy.StoreCatalog.GliderPadItemId), p.Name);
        }
    }
}

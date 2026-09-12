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
        _storeController = new StoreController(NullLogger<StoreController>.Instance);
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
        Assert.IsType<OkResult>(result);
    }
}

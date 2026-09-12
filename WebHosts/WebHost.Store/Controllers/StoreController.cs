using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using WebHost.Store.Models;

namespace WebHost.Store.Controllers;

[ApiController]
public class StoreController : ControllerBase
{
    private readonly ILogger<StoreController> _logger;

    public StoreController(ILogger<StoreController> logger)
    {
        _logger = logger;
    }

    [HttpGet]
    [Route("")]
    public ActionResult Index()
    {
        return Ok();
    }

    [HttpGet]
    [Route("products.json")]
    [Route("store/products.json")]
    [Route("api/v1/products.json")]
    [Produces("application/json")]
    public ActionResult<List<StoreProduct>> GetProducts()
    {
        var products = new List<StoreProduct>
        {
            new StoreProduct
            {
                Id = 1,
                Name = "LGV - 'Cobra' XLR",
                Description = "High-performance civilian ground transport vehicle.",
                Active = true,
                Approved = true,
                Featured = true,
                LowestPrice = 175,
                SdbId = 76352,
                SdbType = "vehicle",
                OverviewImage = "icons/store/cobra_xlr.png",
                BestDiscount = 0,
                CreatedAt = "2026-01-01T00:00:00Z"
            },
            new StoreProduct
            {
                Id = 2,
                Name = "Battleframe Warpaint - Midnight",
                Description = "Deep midnight matte finish for all frame chassis.",
                Active = true,
                Approved = true,
                Featured = true,
                LowestPrice = 45,
                SdbId = 81204,
                SdbType = "customization",
                OverviewImage = "icons/store/warpaint_midnight.png",
                BestDiscount = 10,
                CreatedAt = "2026-01-01T00:00:00Z"
            },
            new StoreProduct
            {
                Id = 3,
                Name = "Glider Wings - Celestial",
                Description = "Custom luminous glider wings with energy contrails.",
                Active = true,
                Approved = true,
                Featured = true,
                LowestPrice = 120,
                SdbId = 84910,
                SdbType = "glider",
                OverviewImage = "icons/store/glider_celestial.png",
                BestDiscount = 0,
                CreatedAt = "2026-01-01T00:00:00Z"
            },
            new StoreProduct
            {
                Id = 4,
                Name = "ARES Supply Crate (x5)",
                Description = "Consumables, ammunition, and crafting resources bundle.",
                Active = true,
                Approved = true,
                Featured = true,
                LowestPrice = 50,
                SdbId = 91040,
                SdbType = "consumable",
                OverviewImage = "icons/store/ares_crate.png",
                BestDiscount = 15,
                CreatedAt = "2026-01-01T00:00:00Z"
            },
            new StoreProduct
            {
                Id = 5,
                Name = "VIP Membership (30 Days)",
                Description = "30-day VIP status bonus: +20% XP, +20% Crystite, bonus calldown slots.",
                Active = true,
                Approved = true,
                Featured = true,
                LowestPrice = 100,
                SdbId = 95200,
                SdbType = "service",
                OverviewImage = "icons/store/vip_30d.png",
                BestDiscount = 0,
                CreatedAt = "2026-01-01T00:00:00Z"
            }
        };

        return Ok(products);
    }
}
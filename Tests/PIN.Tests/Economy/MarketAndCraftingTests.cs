using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.InGameApi.Controllers;
using WebHost.Market.Controllers;
using WebHost.Market.Data;
using Xunit;

namespace PIN.Tests.Economy;

public class MarketAndCraftingTests
{
    private readonly MarketController _marketController;
    private readonly ManufacturingController _manufacturingController;
    private readonly SocialDataController _socialController;
    private readonly string _testCharId;

    public MarketAndCraftingTests()
    {
        var options = new DbContextOptionsBuilder<MarketDbContext>()
            .UseSqlite("DataSource=market_test_" + Guid.NewGuid().ToString("N") + ".db")
            .Options;
        var db = new MarketDbContext(options);
        db.Database.EnsureCreated();
        
        db.Listings.Add(new MarketListing
        {
            Id = 500000,
            CharacterGuid = 9168405683928077054,
            ItemSdbId = 10,
            ItemToken = "10",
            Price = 1,
            Quantity = 5000,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (30 * 86400),
            Status = "active"
        });
        db.Listings.Add(new MarketListing
        {
            Id = 500001,
            CharacterGuid = 9168405683928077054,
            ItemSdbId = 76331,
            ItemToken = "76331",
            Price = 250,
            Quantity = 5,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (30 * 86400),
            Status = "active"
        });
        db.SaveChanges();

        var chars = new CharactersRepository();
        var charCreate = new CharacterCreate { Name = "TestUser" + Guid.NewGuid().ToString("N").Substring(0, 5), StartClassId = 76331 };
        var testChar = chars.CreateCharacter(charCreate);
        _testCharId = testChar.CharacterGuid.ToString();

        for (int i = 0; i < 5; i++)
        {
            chars.AddBagItem(testChar.CharacterGuid, new Items { ItemSdbId = 10, ItemId = (ulong)Guid.NewGuid().GetHashCode() });
        }

        _marketController = new MarketController(NullLogger<MarketController>.Instance, db, chars);
        _manufacturingController = new ManufacturingController();
        _socialController = new SocialDataController();
    }

    [Fact]
    public void Market_SearchItemSdbIds_ReturnsResults()
    {
        var req = new MarketSearchRequest
        {
            ItemSdbIds = [10, 76331],
            Page = 1,
        };
        _marketController.CreateListing(_testCharId, new CreateListingRequest { ItemSdbId = 10, PricePerUnit = 9, Quantity = 1 });

        var result = _marketController.SearchItemSdbIds(req) as OkObjectResult;
        Assert.NotNull(result);
        var json = ToJson(result!);
        Assert.Equal(1, (int)json["page"]!);
        Assert.NotEmpty(json["results"]!.AsArray());
    }

    [Fact]
    public void Market_SearchToken_ReturnsOrderBook()
    {
        _marketController.CreateListing(_testCharId, new CreateListingRequest { ItemSdbId = 10, PricePerUnit = 9, Quantity = 1 });
        var result = _marketController.SearchToken("10") as OkObjectResult;
        Assert.NotNull(result);
        var json = ToJson(result!);
        Assert.Equal("10", (string)json["token"]!);
        Assert.True((int)json["lowest_price"]! > 0);
    }

    [Fact]
    public void Market_CreateAndCancelListing_Works()
    {
        var createReq = new CreateListingRequest
        {
            ItemSdbId = 10,
            Price = 100,
            Quantity = 2,
        };

        var createResult = _marketController.CreateListing(_testCharId, createReq) as OkObjectResult;
        Assert.NotNull(createResult);
        var createJson = ToJson(createResult!);
        Assert.True((bool)createJson["success"]!);
        ulong listingId = (ulong)createJson["listing"]!["Id"]!;

        var cancelResult = _marketController.CancelListing(_testCharId, listingId.ToString()) as OkObjectResult;
        Assert.NotNull(cancelResult);
        var cancelJson = ToJson(cancelResult!);
        Assert.True((bool)cancelJson["success"]!);
    }

    [Fact]
    public void Market_BuyOrders_CreateAndCancel_Works()
    {
        var orderReq = new CreateBuyOrderRequest
        {
            ItemSdbId = 76331,
            Price = 200,
            Quantity = 1,
        };

        var createResult = _marketController.CreateBuyOrder(_testCharId, orderReq) as OkObjectResult;
        Assert.NotNull(createResult);
        var createJson = ToJson(createResult!);
        Assert.True((bool)createJson["success"]!);
        ulong orderId = (ulong)createJson["buy_order"]!["Id"]!;

        var cancelResult = _marketController.CancelBuyOrder(_testCharId, orderId.ToString()) as OkObjectResult;
        Assert.NotNull(cancelResult);
        var cancelJson = ToJson(cancelResult!);
        Assert.True((bool)cancelJson["success"]!);
    }

    [Fact]
    public void Market_BuyListing_Works()
    {
        var createReq = new CreateListingRequest { ItemSdbId = 10, Price = 100, Quantity = 1 };
        var createResult = _marketController.CreateListing(_testCharId, createReq) as OkObjectResult;
        var createJson = ToJson(createResult!);
        ulong listingId = (ulong)createJson["listing"]!["Id"]!;

        var chars = new CharactersRepository();
        var charCreate = new CharacterCreate { Name = "BuyerTest", StartClassId = 76331 };
        var buyer = chars.CreateCharacter(charCreate);
        chars.UpdateCurrencies(buyer.CharacterGuid, 200, 0);

        var buyResult = _marketController.BuyListing(buyer.CharacterGuid.ToString(), listingId.ToString()) as OkObjectResult;
        Assert.NotNull(buyResult);
        var buyJson = ToJson(buyResult!);
        Assert.Equal(1u, (uint)buyJson["quantity"]!);
        Assert.InRange((long)buyJson["total_price"]!, 1L, 100L); // the market DB may hold cheaper older listings
    }

    [Fact]
    public void Market_Purchase_And_Search_Use_Client_Shape()
    {
        _marketController.CreateListing(_testCharId, new CreateListingRequest { ItemSdbId = 10, PricePerUnit = 7, Quantity = 3 });
        var search = ToJson(_marketController.SearchToken("10"));
        Assert.NotNull(search["listings"]);
        Assert.NotNull(search["orders"]);

        var chars = new CharactersRepository();
        var buyer = chars.CreateCharacter(new CharacterCreate { Name = "PurchaseTest", StartClassId = 76331 });
        chars.UpdateCurrencies(buyer.CharacterGuid, 1000, 0);
        var res = _marketController.Purchase(buyer.CharacterGuid.ToString(), new PurchaseRequest
        {
            ItemSdbId = 10,
            Products = [new PurchaseProduct { Quantity = 2, PricePerUnit = 7 }]
        }) as OkObjectResult;
        Assert.NotNull(res);
        var json = ToJson(res!);
        Assert.Equal(2u, (uint)json["quantity"]!);
        Assert.InRange((long)json["total_price"]!, 2L, 14L);

        var tooMany = _marketController.Purchase(buyer.CharacterGuid.ToString(), new PurchaseRequest
        {
            ItemSdbId = 10,
            Products = [new PurchaseProduct { Quantity = 4000000, PricePerUnit = 7 }]
        });
        Assert.IsType<BadRequestObjectResult>(tooMany);
    }

    [Fact]
    public void Manufacturing_GetWorkbenches_ReturnsSlots()
    {
        var res = _manufacturingController.GetWorkbenches(_testCharId);
        var json = ToJson(res);
        ulong guid = ulong.Parse(_testCharId);
        Assert.Equal(guid, (ulong)json["character_guid"]!);
        Assert.Equal(8, (int)json["max_slots"]!);
        Assert.NotEmpty(json["slots"]!.AsArray());
    }

    [Fact]
    public void Manufacturing_GetCerts_ReturnsCertList()
    {
        var res = _manufacturingController.GetCerts(_testCharId);
        var json = ToJson(res);
        ulong guid = ulong.Parse(_testCharId);
        Assert.Equal(guid, (ulong)json["character_guid"]!);
        Assert.NotEmpty(json["certificates"]!.AsArray());
    }

    [Fact]
    public void Manufacturing_PreviewRecipe_ReturnsCalculation()
    {
        var previewReq = new CraftPreviewRequest
        {
            RecipeId = 10001,
            CrystiteCost = 150,
            DurationSeconds = 45,
            OutputItemSdbId = 76331,
            OutputQuantity = 1,
        };

        var res = _manufacturingController.PreviewRecipe(_testCharId, previewReq);
        var json = ToJson(res);
        Assert.Equal(10001u, (uint)json["recipe_id"]!);
        Assert.Equal(150u, (uint)json["crystite_cost"]!);
        Assert.Equal(45u, (uint)json["duration_seconds"]!);
    }

    [Fact]
    public void Manufacturing_CraftWorkflow_StartAndClaim_Succeeds()
    {
        var startReq = new StartCraftRequest
        {
            RecipeId = 20002,
            ItemSdbId = 5555,
            Quantity = 1,
            DurationSeconds = 0,
        };

        var craftRes = _manufacturingController.StartCraft(_testCharId, startReq);
        var craftJson = ToJson(craftRes);
        Assert.True((bool)craftJson["success"]!);
        uint slotId = (uint)craftJson["slot"]!["SlotId"]!;

        var claimRes = _manufacturingController.ClaimItem(_testCharId, new ClaimRequest { SlotId = slotId });
        var claimJson = ToJson(claimRes);
        Assert.True((bool)claimJson["success"]!);
        Assert.Equal(5555u, (uint)claimJson["claimed"]!["item_sdb_id"]!);
    }

    [Fact]
    public void InGameApi_Social_FriendList_ReturnsList()
    {
        var res = _socialController.FriendList();
        var json = ToJson(res);
        Assert.NotNull(json["friends"]);
        Assert.NotEmpty(json["friends"]!.AsArray());
    }

    private static JsonNode ToJson(object obj)
    {
        if (obj is ObjectResult actionResult)
        {
            return JsonSerializer.SerializeToNode(actionResult.Value)!;
        }

        return JsonSerializer.SerializeToNode(obj)!;
    }
}

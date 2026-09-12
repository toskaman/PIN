using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WebHost.InGameApi.Controllers;
using WebHost.Market.Controllers;
using Xunit;

namespace PIN.Tests.Economy;

public class MarketAndCraftingTests
{
    private readonly MarketController _marketController;
    private readonly ManufacturingController _manufacturingController;
    private readonly SocialDataController _socialController;

    public MarketAndCraftingTests()
    {
        _marketController = new MarketController(NullLogger<MarketController>.Instance);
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

        var result = _marketController.SearchItemSdbIds(req) as OkObjectResult;
        Assert.NotNull(result);
        var json = ToJson(result!);
        Assert.Equal(1, (int)json["page"]!);
        Assert.NotEmpty(json["results"]!.AsArray());
    }

    [Fact]
    public void Market_SearchToken_ReturnsOrderBook()
    {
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

        var createResult = _marketController.CreateListing("9999", createReq) as OkObjectResult;
        Assert.NotNull(createResult);
        var createJson = ToJson(createResult!);
        Assert.True((bool)createJson["success"]!);
        ulong listingId = (ulong)createJson["listing"]!["Id"]!;

        var cancelResult = _marketController.CancelListing("9999", listingId.ToString()) as OkObjectResult;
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

        var createResult = _marketController.CreateBuyOrder("8888", orderReq) as OkObjectResult;
        Assert.NotNull(createResult);
        var createJson = ToJson(createResult!);
        Assert.True((bool)createJson["success"]!);
        ulong orderId = (ulong)createJson["buy_order"]!["Id"]!;

        var cancelResult = _marketController.CancelBuyOrder("8888", orderId.ToString()) as OkObjectResult;
        Assert.NotNull(cancelResult);
        var cancelJson = ToJson(cancelResult!);
        Assert.True((bool)cancelJson["success"]!);
    }

    [Fact]
    public void Manufacturing_GetWorkbenches_ReturnsSlots()
    {
        var res = _manufacturingController.GetWorkbenches("1001");
        var json = ToJson(res);
        Assert.Equal(1001ul, (ulong)json["character_guid"]!);
        Assert.Equal(8, (int)json["max_slots"]!);
        Assert.NotEmpty(json["slots"]!.AsArray());
    }

    [Fact]
    public void Manufacturing_GetCerts_ReturnsCertList()
    {
        var res = _manufacturingController.GetCerts("1001");
        var json = ToJson(res);
        Assert.Equal(1001ul, (ulong)json["character_guid"]!);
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

        var res = _manufacturingController.PreviewRecipe("1001", previewReq);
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

        var craftRes = _manufacturingController.StartCraft("5555", startReq);
        var craftJson = ToJson(craftRes);
        Assert.True((bool)craftJson["success"]!);
        uint slotId = (uint)craftJson["slot"]!["SlotId"]!;

        var claimRes = _manufacturingController.ClaimItem("5555", new ClaimRequest { SlotId = slotId });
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

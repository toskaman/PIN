using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Accounts;
using Xunit;

namespace PIN.Tests.Accounts;

public class GarageSlotOwnershipTests
{
    [Theory]
    [InlineData("123456789")]
    [InlineData("987654321")]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public void GarageSlots_DoesNotExposeAnotherAccountsCapturedLoadout(string characterId)
    {
        // The real garage UI builds owned frames from Player.GetLoadoutList (GSS).
        // HTTP rows can augment a frame only when their item_guid matches that GSS loadout.
        var controller = new AccountsController();

        var json = JsonSerializer.Serialize(controller.GarageSlots(characterId));

        Assert.Equal("[]", json);
    }

    [Fact]
    public void Purchases_WithoutGameServer_ReturnHttpErrorToClient()
    {
        var controller = new AccountsController();

        var purchase = Assert.IsType<ObjectResult>(controller.PurchaseBattleframe(
            "123456789", new PurchaseFrameReq { SdbId = 76335, CurrencyType = "battleframe_token" }));
        var trade = Assert.IsType<ObjectResult>(controller.TradePurchase(
            "123456789", new TradePurchaseReq { ProductId = 85001, PriceId = 1 }));

        // Round 6: purchases are priced and executed by the game server; without it the client gets an HTTP error.
        Assert.Equal(503, purchase.StatusCode);
        Assert.Equal(503, trade.StatusCode);
        Assert.DoesNotContain("\"success\":true", JsonSerializer.Serialize(purchase.Value));
    }

    [Fact]
    public void BridgedTransactions_WithoutGameServer_FailWithHttpErrorAndNoSuccess()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pin-bridge-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        WebHost.ClientApi.Services.TransactionBridgeClient.DirectoryOverride = dir;
        WebHost.ClientApi.Services.TransactionBridgeClient.Timeout = System.TimeSpan.FromMilliseconds(200);
        try
        {
            var controller = new AccountsController();
            var perks = Assert.IsAssignableFrom<ObjectResult>(controller.GarageSlotPerksPost(
                "123456789", "25775", new GarageSlotPerksPostReq { Perks = [123u] }));
            var repair = Assert.IsAssignableFrom<ObjectResult>(controller.RepairItems(
                "123456789", new RepairItemsReq { ItemIds = [123UL], RepairLevel = 5 }));
            var unlock = Assert.IsAssignableFrom<ObjectResult>(controller.UnlockSlot(
                "123456789", new UnlockSlotReq { FrameId = "76335", SlotId = "6" }));

            Assert.Equal(503, perks.StatusCode);
            Assert.Equal(503, repair.StatusCode);
            Assert.Equal(503, unlock.StatusCode);

            var malformed = Assert.IsAssignableFrom<ObjectResult>(controller.GarageSlotPerksPost("x", "y", null));
            Assert.Equal(400, malformed.StatusCode);
        }
        finally
        {
            WebHost.ClientApi.Services.TransactionBridgeClient.DirectoryOverride = PIN.Tests.TestHelpers.BridgeIsolation.Directory;
            WebHost.ClientApi.Services.TransactionBridgeClient.Timeout = PIN.Tests.TestHelpers.BridgeIsolation.Timeout;
        }
    }
}

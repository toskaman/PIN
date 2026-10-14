using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace PIN.Tests.Network;

/// <summary>
/// ASP.NET Core does not understand <c>HttpResponseMessage</c> return values: it serializes
/// them as a JSON object describing the message. These endpoints used to do that, so the
/// client received metadata instead of the page / alert list.
/// </summary>
public class WebPageContractTests
{
    [Fact]
    public void ClientApi_LoginAlerts_IsJsonArray()
    {
        // AccountLogin.lua: for index, alert in ipairs(resp) ... alert.message
        var result = new WebHost.ClientApi.Login.LoginController().GetLoginAlerts();
        Assert.IsAssignableFrom<IEnumerable>(result);
        Assert.Empty((IEnumerable<object>)result);
    }

    [Fact]
    public void InGameApi_LoginAlerts_ReturnsHtmlBody()
    {
        var result = new WebHost.InGameApi.Controllers.LoginAlertsController().GetLoginAlerts();
        Assert.IsType<ContentResult>(result);
        Assert.StartsWith("text/html", result.ContentType);
        Assert.Contains("<html>", result.Content);
        Assert.Contains("charset=\"utf-8\"", result.Content);
    }

    [Fact]
    public void InGameApi_PanelManager_ReturnsHtmlBody()
    {
        var result = new WebHost.InGameApi.Controllers.PanelManagerController().GetPanelManager();
        Assert.StartsWith("text/html", result.ContentType);
        Assert.Contains("<html>", result.Content);
    }
}

public class StoreRouteContractTests
{
    [Fact]
    public void BattleframesForSale_IsAMapOfAdvancedFrames_WithClientPrices()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new WebHost.ClientApi.Accounts.AccountsController().BattleframesForSale());
        Assert.StartsWith("{", json);
        Assert.Contains("\"76133\":{\"unlocked\":false,\"redbean\":100,\"battleframe_token\":10}", json);
        Assert.DoesNotContain("\"76164\"", json); // Accord frames are not sold
    }

    [Fact]
    public void TradeProducts_MatchInventoryAndPerkSelectionLua()
    {
        var trade = new WebHost.ClientApi.Controllers.TradeController();
        var expansions = System.Text.Json.JsonSerializer.Serialize(trade.InventoryExpansion());
        Assert.StartsWith("[", expansions);
        Assert.Contains("\"prices\":[{\"id\":1001,\"amount\":5,\"currency_type\":\"redbeans\"}]", expansions);
        var respec = System.Text.Json.JsonSerializer.Serialize(trade.GarageSlotPerkRespec());
        Assert.Contains("\"amount\":1,\"currency_type\":\"redbeans\"", respec);
        Assert.Contains("\"currency_type\":\"credit\"", System.Text.Json.JsonSerializer.Serialize(trade.GetTradeProductByItem(138461)));
        Assert.Equal("[]", System.Text.Json.JsonSerializer.Serialize(trade.GetTradeProductByItem(85001)));
    }
}

public class ControllerActivationTests
{
    /// <summary>Round 6 smoke finding: two public constructors without a marked one made DI fail (HTTP 500).</summary>
    [Fact]
    public void ControllersWithSeveralConstructors_MarkTheDiConstructor()
    {
        var types = typeof(WebHost.ClientApi.Controllers.CurrencyExchangeController).Assembly.GetTypes()
            .Where(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t) && !t.IsAbstract);
        foreach (var t in types)
        {
            var ctors = t.GetConstructors();
            if (ctors.Length > 1)
            {
                Assert.Contains(ctors, c => c.GetCustomAttributes(typeof(Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructorAttribute), false).Length > 0);
            }
        }
    }
}

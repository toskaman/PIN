using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Oracle;
using WebHost.ClientApi.Services;
using WebHost.OperatorApi.Capability;
using WebHost.OperatorApi.Controllers;
using WebHost.Store.Controllers;
using Xunit;

namespace PIN.Tests.Accounts;

[Collection("CharactersFile")]
public sealed class EndpointSchemeTests
{
    [Theory]
    [InlineData("http")]
    [InlineData("https")]
    public async Task OperatorDiscoveryPreservesResolvedRequestScheme(string scheme)
    {
        var controller = new CapabilityController(NullLogger<CapabilityController>.Instance, new CapabilityRepository())
        {
            ControllerContext = Context(scheme, "release.example:4400"),
        };
        var hosts = await controller.CheckAsync("prod", 1962);
        foreach (var property in typeof(HostInformation).GetProperties().Where(p => p.PropertyType == typeof(string)))
        {
            var value = Assert.IsType<string>(property.GetValue(hosts));
            var endpoint = new Uri(value);
            Assert.Equal(scheme, endpoint.Scheme);
            Assert.Equal("release.example", endpoint.Host);
        }
    }

    [Fact]
    public async Task OperatorDoesNotReadUnprocessedForwardedProtoHeader()
    {
        var controller = new CapabilityController(NullLogger<CapabilityController>.Instance, new CapabilityRepository())
        {
            ControllerContext = Context("http", "release.example:4400"),
        };
        controller.Request.Headers["X-Forwarded-Proto"] = "https";
        var hosts = await controller.CheckAsync("prod", 1962);
        Assert.StartsWith("http://", hosts.ClientapiHost);
    }

    [Theory]
    [InlineData("http")]
    [InlineData("https")]
    public void OracleOverridesPreserveResolvedSchemeAndUdpHost(string scheme)
    {
        var previous = AccountStore.Shared;
        var directory = Path.Combine(Path.GetTempPath(), "pin-oracle-scheme-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            AccountStore.Shared = new AccountStore(directory) { Mode = "open" };
            var controller = new OracleController { ControllerContext = Context(scheme, "release.example:4402") };
            var ticket = controller.GetOracleTicket();
            Assert.Equal($"{scheme}://release.example:4402", ticket.OperatorOverride.ClientapiHost);
            Assert.Equal($"{scheme}://release.example:4403", ticket.OperatorOverride.IngameHost);
            Assert.StartsWith("release.example:", ticket.MatrixUrl);
        }
        finally
        {
            AccountStore.Shared = previous;
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData("http")]
    [InlineData("https")]
    public void StoreImageUrlsPreserveResolvedSchemeAndPort(string scheme)
    {
        var path = Path.Combine(Path.GetTempPath(), "pin-scheme-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var controller = new StoreController(NullLogger<StoreController>.Instance, new CharactersRepository(path))
            {
                ControllerContext = Context(scheme, "release.example:4406"),
            };
            var response = Assert.IsType<OkObjectResult>(controller.GetProducts().Result);
            var products = Assert.IsType<System.Collections.Generic.List<WebHost.Store.Models.StoreProduct>>(response.Value);
            Assert.NotEmpty(products);
            Assert.All(products, product => Assert.StartsWith($"{scheme}://release.example:4406/", product.OverviewImage));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static ControllerContext Context(string scheme, string host)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);
        return new ControllerContext { HttpContext = context };
    }
}

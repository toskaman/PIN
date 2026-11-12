using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Services;
using Xunit;

namespace PIN.Tests.Accounts;

[Collection("CharactersFile")]
public class AccountFilterOwnershipTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/store")]
    [InlineData("/store/index")]
    [InlineData("/billing/packages")]
    [InlineData("/vip")]
    [InlineData("/product_overview")]
    [InlineData("/icons/store/frame_76133.png")]
    [InlineData("/fonts/EurostileLTStd-Demi.otf")]
    [InlineData("/products.json")]
    [InlineData("/store/products.json")]
    [InlineData("/api/v1/products.json")]
    public async Task StrictStorePublicContent_IsReadableWithoutSignature(string path)
    {
        var root = Path.Combine(Path.GetTempPath(), "pin-filter-public-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var previous = AccountStore.Shared;
        try
        {
            AccountStore.Shared = new AccountStore(root);
            var http = new DefaultHttpContext();
            http.Request.Method = "GET";
            http.Request.Host = new HostString("h");
            http.Request.Path = path;
            http.Request.Body = new MemoryStream();
            var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
            var context = new ResourceExecutingContext(action, new List<IFilterMetadata>(), new List<IValueProviderFactory>());
            bool called = false;

            await new AccountFilter().OnResourceExecutionAsync(context, () =>
            {
                called = true;
                return Task.FromResult(new ResourceExecutedContext(action, new List<IFilterMetadata>()));
            });

            Assert.True(called);
            Assert.Null(context.Result);
        }
        finally
        {
            AccountStore.Shared = previous;
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("/api/v1/characters/1/store/state")]
    [InlineData("/api/v1/store/client_probe")]
    public async Task StrictStorePrivateData_StillRequiresSignature(string path)
    {
        var root = Path.Combine(Path.GetTempPath(), "pin-filter-private-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var previous = AccountStore.Shared;
        try
        {
            AccountStore.Shared = new AccountStore(root);
            var http = new DefaultHttpContext();
            http.Request.Method = "GET";
            http.Request.Host = new HostString("h");
            http.Request.Path = path;
            http.Request.Body = new MemoryStream();
            var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
            var context = new ResourceExecutingContext(action, new List<IFilterMetadata>(), new List<IValueProviderFactory>());
            bool called = false;

            await new AccountFilter().OnResourceExecutionAsync(context, () =>
            {
                called = true;
                return Task.FromResult(new ResourceExecutedContext(action, new List<IFilterMetadata>()));
            });

            Assert.False(called);
            Assert.Equal(401, Assert.IsType<ObjectResult>(context.Result).StatusCode);
        }
        finally
        {
            AccountStore.Shared = previous;
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task StrictStoreCatalogWrites_StillRequireSignature()
    {
        var root = Path.Combine(Path.GetTempPath(), "pin-filter-public-write-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var previous = AccountStore.Shared;
        try
        {
            AccountStore.Shared = new AccountStore(root);
            var http = new DefaultHttpContext();
            http.Request.Method = "POST";
            http.Request.Host = new HostString("h");
            http.Request.Path = "/products.json";
            http.Request.Body = new MemoryStream();
            var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
            var context = new ResourceExecutingContext(action, new List<IFilterMetadata>(), new List<IValueProviderFactory>());
            bool called = false;

            await new AccountFilter().OnResourceExecutionAsync(context, () =>
            {
                called = true;
                return Task.FromResult(new ResourceExecutedContext(action, new List<IFilterMetadata>()));
            });

            Assert.False(called);
            Assert.Equal(401, Assert.IsType<ObjectResult>(context.Result).StatusCode);
        }
        finally
        {
            AccountStore.Shared = previous;
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task SignedUnknownCharacter_RejectsLegacyFallbackBeforeController()
    {
        var root = Path.Combine(Path.GetTempPath(), "pin-filter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var previous = AccountStore.Shared;
        try
        {
            var store = new AccountStore(root);
            AccountStore.Shared = store;
            var account = store.Create("owner@test.gg", null, "password1", null).Account!;
            var repository = new CharactersRepository(Path.Combine(root, "characters.json"));
            var http = new DefaultHttpContext();
            http.RequestServices = new ServiceCollection().AddSingleton<ICharactersRepository>(repository).BuildServiceProvider();
            http.Request.Method = "GET";
            http.Request.Host = new HostString("h");
            http.Request.Path = "/api/v3/characters/9999999999999999/inventories/bag";
            http.Request.Body = new MemoryStream();
            http.Request.Headers[Red5Signature.HeaderName] = Red5Signature.BuildHeader(account.Key, account.Uid, "h", http.Request.Path.Value!, [], 0, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var route = new RouteData();
            route.Values["characterId"] = "9999999999999999";
            var action = new ActionContext(http, route, new ActionDescriptor());
            var context = new ResourceExecutingContext(action, new List<IFilterMetadata>(), new List<IValueProviderFactory>());
            bool called = false;
            await new AccountFilter().OnResourceExecutionAsync(context, () =>
            {
                called = true;
                return Task.FromResult(new ResourceExecutedContext(action, new List<IFilterMetadata>()));
            });
            Assert.False(called);
            Assert.Equal(404, Assert.IsType<ObjectResult>(context.Result).StatusCode);
        }
        finally
        {
            AccountStore.Shared = previous;
            Directory.Delete(root, true);
        }
    }
}

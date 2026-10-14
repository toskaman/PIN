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

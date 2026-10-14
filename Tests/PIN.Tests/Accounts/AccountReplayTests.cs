using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using WebHost.ClientApi.Services;
using Xunit;

namespace PIN.Tests.Accounts;

public class AccountReplayTests
{
    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public async Task MutationSignature_AdmitsExactlyOneConcurrentRequest_AndSurvivesStoreReload(string method)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pin-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new AccountStore(dir);
            var account = store.Create("replay@test.gg", null, "password1", null).Account!;
            var header = Red5Signature.BuildHeader(account.Key, account.Uid, "h", "/p", [], 0, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => AccountFilter.AuthenticateAsync(Request(header, method), store))));
            Assert.Single(results.Where(r => r.Account != null));
            Assert.All(results.Where(r => r.Account == null), r => Assert.Equal("ERR_REPLAYED_SIGNATURE", r.Failure));
            Assert.Equal("ERR_REPLAYED_SIGNATURE", (await AccountFilter.AuthenticateAsync(Request(header, method), new AccountStore(dir))).Failure);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ReadRetry_RemainsAllowed_ButCannotReuseNonceForMutation()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pin-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new AccountStore(dir);
            var account = store.Create("read@test.gg", null, "password1", null).Account!;
            var header = Red5Signature.BuildHeader(account.Key, account.Uid, "h", "/p", [], 0, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Assert.NotNull((await AccountFilter.AuthenticateAsync(Request(header, "GET"), store)).Account);
            Assert.NotNull((await AccountFilter.AuthenticateAsync(Request(header, "GET"), store)).Account);
            Assert.Equal("ERR_REPLAYED_SIGNATURE", (await AccountFilter.AuthenticateAsync(Request(header, "POST"), store)).Failure);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ReadNonce_DoesNotBlockWriteOnAnotherRoute()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pin-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new AccountStore(dir);
            var account = store.Create("route@test.gg", null, "password1", null).Account!;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert.True(store.TryConsumeNonce(account.Uid, "0123456789abcdef", now + 60, true, "/state"));
            Assert.True(store.TryConsumeNonce(account.Uid, "0123456789abcdef", now + 60, false, "/buy"));
            Assert.False(store.TryConsumeNonce(account.Uid, "0123456789abcdef", now + 60, false, "/buy"));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static HttpRequest Request(string header, string method)
    {
        var request = new DefaultHttpContext().Request;
        request.Method = method;
        request.Host = new HostString("h");
        request.Path = "/p";
        request.Body = new MemoryStream();
        request.Headers[Red5Signature.HeaderName] = header;
        return request;
    }

    [Fact]
    public async Task FreshNonceAccepted_CorruptNonceStoreFailsClosed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pin-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new AccountStore(dir);
            var account = store.Create("fresh@test.gg", null, "password1", null).Account!;
            string Header(string nonce) => Red5Signature.BuildHeader(account.Key, account.Uid, "h", "/p", [], 0, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), nonce);
            Assert.NotNull((await AccountFilter.AuthenticateAsync(Request(Header("0001000200030004"), "POST"), store)).Account);
            Assert.NotNull((await AccountFilter.AuthenticateAsync(Request(Header("0001000200030005"), "POST"), store)).Account);
            File.WriteAllText(Path.Combine(dir, "account-nonces.json"), "broken");
            Assert.Equal("ERR_NONCE_STORAGE", (await AccountFilter.AuthenticateAsync(Request(Header("0001000200030006"), "POST"), store)).Failure);
        }
        finally { Directory.Delete(dir, true); }
    }
}

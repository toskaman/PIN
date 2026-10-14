using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using WebHost.ClientApi.Services;
using Xunit;

namespace PIN.Tests.Accounts;

/// <summary>Round 7: accounts bound to the client's X-Red5-Signature.</summary>
public class AccountSignatureTests
{
    private static AccountStore NewStore(out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "pin-accounts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, AccountStore.FileName), "{\"Mode\":\"open\",\"Accounts\":[]}");
        return new AccountStore(dir);
    }

    [Fact]
    public void MissingOrMalformedAccountConfig_DoesNotOpenAuthentication()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pin-accounts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Assert.True(new AccountStore(dir).Strict);
        File.WriteAllText(Path.Combine(dir, AccountStore.FileName), "{broken");
        Assert.True(new AccountStore(dir).Strict);
        Assert.True(new AccountStore(null).Strict);
        Assert.True(Shared.Common.Accounts.LoginGrants.IsStrictMode(dir));
        Assert.True(Shared.Common.Accounts.LoginGrants.IsStrictMode(null));

        File.WriteAllText(Path.Combine(dir, AccountStore.FileName), "{}");
        Assert.True(new AccountStore(dir).Strict);
        File.WriteAllText(Path.Combine(dir, AccountStore.FileName), "{\"Mode\":\"unexpected\",\"Accounts\":[]}");
        Assert.True(new AccountStore(dir).Strict);
    }

    [Fact]
    public void Derivation_IsDeterministic_CaseInsensitiveOnEmail()
    {
        Assert.Equal(Red5Signature.Uid("Pilot@Example.com"), Red5Signature.Uid("pilot@example.com"));
        Assert.Equal(28, Red5Signature.Uid("pilot@example.com").Length); // Base64 of a SHA-1
        var key = Red5Signature.Key("pilot@example.com", "hunter22");
        Assert.Equal(40, key.Length);
        Assert.Equal(key, key.ToLowerInvariant());
        Assert.NotEqual(key, Red5Signature.Key("pilot@example.com", "hunter23"));
    }

    [Fact]
    public void Header_RoundTrips_AndTamperingFails()
    {
        var key = Red5Signature.Key("a@b.c", "secret1");
        var uid = Red5Signature.Uid("a@b.c");
        var header = Red5Signature.BuildHeader(key, uid, "localhost:4402", "/api/v2/characters/list", [], 42, 1_790_000_000);
        var parsed = Red5Signature.Parse(header)!;

        Assert.Equal(uid, parsed.Uid); // URL-decoded
        Assert.Equal(42ul, parsed.CharacterId);
        Assert.True(Red5Signature.Verify(parsed, key));
        Assert.False(Red5Signature.Verify(parsed, Red5Signature.Key("a@b.c", "secret2")));
        Assert.False(Red5Signature.Verify(Red5Signature.Parse(header.Replace("cid=42", "cid=43"))!, key));
    }

    [Fact]
    public void Store_CreatesAccounts_WithoutKeepingThePassword()
    {
        var store = NewStore(out var dir);
        var (account, error) = store.Create("new@pilot.gg", "new@pilot.gg", "correct horse", "correct horse");
        Assert.Null(error);
        Assert.Equal(Red5Signature.Uid("new@pilot.gg"), account!.Uid);
        Assert.Equal("ERR_ACCOUNT_EXISTS", store.Create("NEW@pilot.gg", null, "whatever1", null).Error);
        Assert.Equal("ERR_PASSWORD_MISMATCH", store.Create("x@y.z", null, "abcdef", "abcdeg").Error);
        Assert.Equal("ERR_INVALID_EMAIL", store.Create("nope", null, "abcdef", null).Error);

        var file = File.ReadAllText(Path.Combine(dir, AccountStore.FileName));
        Assert.DoesNotContain("correct horse", file);
        Assert.NotNull(new AccountStore(dir).FindByUid(account.Uid)); // persisted
        Assert.False(store.Strict); // default mode stays compatible
    }

    [Fact]
    public async Task Authenticate_AcceptsTheSignedAccount_AndChecksTheBody()
    {
        var store = NewStore(out _);
        store.Create("sig@pilot.gg", null, "pass1234", null);
        var key = Red5Signature.Key("sig@pilot.gg", "pass1234");
        var uid = Red5Signature.Uid("sig@pilot.gg");
        var body = Encoding.UTF8.GetBytes("{\"name\":\"Toska\"}");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var ok = Request(Red5Signature.BuildHeader(key, uid, "h", "/api/v1/characters", body, 0, now), body);
        ok.Host = new HostString("h");
        ok.Path = "/api/v1/characters";
        var (account, failure) = await AccountFilter.AuthenticateAsync(ok, store);
        Assert.Null(failure);
        Assert.Equal(uid, account!.Uid);
        Assert.Equal(0, ok.Body.Position); // body still readable by model binding

        var tampered = Request(Red5Signature.BuildHeader(key, uid, "h", "/api/v1/characters", body, 0, now), Encoding.UTF8.GetBytes("{\"name\":\"Evil\"}"));
        tampered.Host = new HostString("h");
        tampered.Path = "/api/v1/characters";
        Assert.Equal("ERR_BAD_BODY", (await AccountFilter.AuthenticateAsync(tampered, store)).Failure);

        var stale = Request(Red5Signature.BuildHeader(key, uid, "h", "/p", [], 0, now - 7200), []);
        Assert.Equal("ERR_STALE_SIGNATURE", (await AccountFilter.AuthenticateAsync(stale, store)).Failure);

        var stranger = Request(Red5Signature.BuildHeader(key, Red5Signature.Uid("who@x.y"), "h", "/p", [], 0, now), []);
        Assert.Equal("ERR_UNKNOWN_ACCOUNT", (await AccountFilter.AuthenticateAsync(stranger, store)).Failure);
        Assert.Equal("ERR_NOT_SIGNED", (await AccountFilter.AuthenticateAsync(Request(null, []), store)).Failure);
    }

    [Fact]
    public async Task Authenticate_RejectsUnsignedRequestFieldsAndCrossRouteReplay()
    {
        var store = NewStore(out _);
        store.Create("sig@pilot.gg", null, "pass1234", null);
        var key = Red5Signature.Key("sig@pilot.gg", "pass1234");
        var uid = Red5Signature.Uid("sig@pilot.gg");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var good = Red5Signature.BuildHeader(key, uid, "localhost:4402", "/api/v2/characters/list", [], 0, now);

        HttpRequest Build(string header, string path = "/api/v2/characters/list", string host = "localhost:4402")
        {
            var request = Request(header, []);
            request.Host = new HostString(host);
            request.Path = path;
            return request;
        }

        Assert.Equal("ERR_BAD_PATH", (await AccountFilter.AuthenticateAsync(Build(good, "/api/v1/characters"), store)).Failure);
        Assert.Equal("ERR_BAD_HOST", (await AccountFilter.AuthenticateAsync(Build(good, host: "other:4402"), store)).Failure);
        foreach (var parameters in new[]
                 {
                     $"ver=2&nonce=0001000200030004&uid={Uri.EscapeDataString(uid)}&host=localhost%3A4402&path=%2Fapi%2Fv2%2Fcharacters%2Flist&hbody={Red5Signature.BodyHash([])}&cid=0",
                     $"ver=2&tc={now}&nonce=0001000200030004&uid={Uri.EscapeDataString(uid)}&host=localhost%3A4402&path=%2Fapi%2Fv2%2Fcharacters%2Flist&cid=0",
                 })
        {
            Assert.NotNull((await AccountFilter.AuthenticateAsync(Build($"Red5 {Red5Signature.Sign(key, parameters)} {parameters}"), store)).Failure);
        }
    }

    [Theory]
    [InlineData("localhost", "localhost:4402", true)]
    [InlineData("LOCALHOST", "localhost:4402", true)]
    [InlineData("localhost:4402", "localhost:4402", true)]
    [InlineData("other", "localhost:4402", false)]
    [InlineData("localhost:4403", "localhost:4402", false)]
    [InlineData("other:4402", "localhost:4402", false)]
    public async Task Authenticate_NativeHostnameAndExplicitAuthorityRemainBound(string signedHost, string requestHost, bool accepted)
    {
        var store = NewStore(out var dir);
        try
        {
            var account = store.Create("native@pilot.gg", null, "pass1234", null).Account!;
            var header = Red5Signature.BuildHeader(account.Key, account.Uid, signedHost, "/api/v2/accounts/login", [], 0,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var request = Request(header, []);
            request.Method = "POST";
            request.Host = new HostString(requestHost);
            request.Path = "/api/v2/accounts/login";
            var result = await AccountFilter.AuthenticateAsync(request, store);
            if (accepted)
            {
                Assert.Null(result.Failure);
                Assert.Equal(account.Uid, result.Account!.Uid);
            }
            else
            {
                Assert.Null(result.Account);
                Assert.Equal("ERR_BAD_HOST", result.Failure);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LoginGrants_BindCharacterToIpAndTime()
    {
        NewStore(out var dir);
        var now = new DateTime(2026, 9, 28, 12, 0, 0, DateTimeKind.Utc);
        var ip = System.Net.IPAddress.Parse("10.0.0.5");
        Shared.Common.Accounts.LoginGrants.Grant(dir, [0x1234_5678_9abc_de00ul], "uid", ip, now);

        Assert.True(Shared.Common.Accounts.LoginGrants.IsGranted(dir, 0x1234_5678_9abc_de42ul, ip, now.AddMinutes(5)));
        Assert.False(Shared.Common.Accounts.LoginGrants.IsGranted(dir, 0x1234_5678_9abc_de00ul, System.Net.IPAddress.Parse("10.0.0.6"), now));
        Assert.False(Shared.Common.Accounts.LoginGrants.IsGranted(dir, 0x1234_5678_9abc_de00ul, ip, now.AddHours(1)));
        Assert.False(Shared.Common.Accounts.LoginGrants.IsGranted(dir, 0x9999_0000_0000_0000ul, ip, now));

        Assert.False(Shared.Common.Accounts.LoginGrants.IsStrictMode(dir));
        new AccountStore(dir).Mode = "strict";
        Assert.True(Shared.Common.Accounts.LoginGrants.IsStrictMode(dir));
    }

    private static HttpRequest Request(string? header, byte[] body)
    {
        var ctx = new DefaultHttpContext();
        if (header != null)
        {
            ctx.Request.Headers[Red5Signature.HeaderName] = header;
        }

        ctx.Request.Body = new MemoryStream(body);
        return ctx.Request;
    }
}

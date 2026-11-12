#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using WebHost.ClientApi.Characters;

namespace WebHost.ClientApi.Services;

/// <summary>
/// Round 7: binds each client API request to the account that signed it (<see cref="Red5Signature"/>) and enforces
/// character ownership on every route with a {characterId}/{characterGuid}. Runs before model binding (resource filter).
/// </summary>
public sealed class AccountFilter : IAsyncResourceFilter
{
    private const string ItemKey = "pin.account";

    /// <summary>Signatures older/newer than this are refused (client and server clocks may drift a little).</summary>
    public static TimeSpan MaxClockSkew { get; set; } = TimeSpan.FromMinutes(30);

    public static Account? Current(HttpContext? context)
        => context != null && context.Items.TryGetValue(ItemKey, out var a) ? a as Account : null;

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        // QA 2026-10-08: game-server-to-web-host calls (market listings/fills) come from loopback, unsigned.
        if (http.Request.Path.StartsWithSegments("/api/internal") && http.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip))
        {
            await next();
            return;
        }

        // Store HTML and its static, non-player-specific resources are loaded by the embedded WebKit without
        // account headers. Keep the exception read-only and path-scoped; character state and purchases still sign.
        if (IsPublicStoreContentRead(http.Request))
        {
            await next();
            return;
        }

        var store = AccountStore.Shared;
        var (account, failure) = await AuthenticateAsync(http.Request, store);

        bool isAccountCreation = HttpMethods.IsPost(http.Request.Method) &&
            string.Equals(http.Request.Path.Value?.TrimEnd('/'), "/api/v2/accounts", StringComparison.OrdinalIgnoreCase);
        if (store.Strict && account == null && !isAccountCreation)
        {
            context.Result = new ObjectResult(new { code = failure ?? "ERR_NOT_SIGNED", message = "A signed request from a known account is required." }) { StatusCode = 401 };
            return;
        }

        // Explicit open mode permits unsigned legacy calls and unknown accounts (single-user / dev compatibility).
        // It refuses tampered signatures for accounts that actually exist in the store.
        if (account == null && http.Request.Headers.ContainsKey(Red5Signature.HeaderName) && failure != "ERR_UNKNOWN_ACCOUNT")
        {
            context.Result = new ObjectResult(new { code = failure, message = "The signed request was refused." }) { StatusCode = 401 };
            return;
        }

        if (account?.Banned == true)
        {
            context.Result = new ObjectResult(new { code = "ERR_ACCOUNT_BANNED", message = "This account is banned." }) { StatusCode = 403 };
            return;
        }

        if (account != null)
        {
            http.Items[ItemKey] = account;
            var denied = CheckOwnership(context, account);
            if (denied != null)
            {
                context.Result = denied;
                return;
            }
        }

        await next();
    }

    private static bool IsPublicStoreContentRead(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var path = request.Path.Value?.TrimEnd('/') ?? string.Empty;
        if (path.Length == 0 || path.Equals("/index", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/store", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/store/index", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/billing/packages", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/vip", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/product_overview", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/products.json", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/store/products.json", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/v1/products.json", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        const string iconPrefix = "/icons/store/";
        if (path.StartsWith(iconPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var name = path[iconPrefix.Length..];
            return name.Length > 0 && !name.Contains('/') && name.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        }

        const string fontPrefix = "/fonts/EurostileLTStd-";
        if (path.StartsWith(fontPrefix, StringComparison.Ordinal))
        {
            var name = path["/fonts/".Length..];
            return name.Length > "EurostileLTStd-.otf".Length && !name.Contains('/') && name.EndsWith(".otf", StringComparison.Ordinal);
        }

        return false;
    }

    public static async Task<(Account? Account, string? Failure)> AuthenticateAsync(HttpRequest request, AccountStore store)
    {
        var parsed = Red5Signature.Parse(request.Headers[Red5Signature.HeaderName].ToString());
        if (parsed == null)
        {
            return (null, "ERR_NOT_SIGNED");
        }

        var account = store.FindByUid(parsed.Uid);
        if (account == null)
        {
            return (null, "ERR_UNKNOWN_ACCOUNT");
        }

        if (!Red5Signature.Verify(parsed, account.Key))
        {
            return (null, "ERR_BAD_SIGNATURE");
        }

        if (!parsed.Fields.TryGetValue("ver", out var version) || version != "2" ||
            !parsed.Fields.TryGetValue("nonce", out var nonce) || nonce.Length != 16 ||
            !parsed.Fields.TryGetValue("cid", out var cid) || !ulong.TryParse(cid, out _) ||
            parsed.Time <= 0 || string.IsNullOrEmpty(parsed.Uid) ||
            !parsed.Fields.TryGetValue("host", out var host) || string.IsNullOrEmpty(host) ||
            !parsed.Fields.TryGetValue("path", out var path) || string.IsNullOrEmpty(path) ||
            parsed.BodyHash.Length != 40)
        {
            return (null, "ERR_BAD_SIGNATURE_FIELDS");
        }

        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - parsed.Time) > MaxClockSkew.TotalSeconds)
        {
            return (null, "ERR_STALE_SIGNATURE");
        }

        // prod-1962 signs the hostname without its separately stored port. Tools may sign the full authority;
        // retain exact authority matching for those signatures so an explicit wrong port remains refused.
        if (!string.Equals(host, request.Host.Value, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(host, request.Host.Host, StringComparison.OrdinalIgnoreCase))
        {
            return (null, "ERR_BAD_HOST");
        }

        if (!string.Equals(path, request.Path.Value, StringComparison.Ordinal) &&
            !string.Equals(path, request.Path.Value + request.QueryString.Value, StringComparison.Ordinal))
        {
            return (null, "ERR_BAD_PATH");
        }

        request.EnableBuffering();
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer);
        request.Body.Position = 0;
        if (!string.Equals(parsed.BodyHash, Red5Signature.BodyHash(buffer.ToArray()), StringComparison.OrdinalIgnoreCase))
        {
            return (null, "ERR_BAD_BODY");
        }

        try
        {
            bool readOnly = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) ||
                            HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method);
            var expiresAt = parsed.Time + (long)Math.Ceiling(MaxClockSkew.TotalSeconds);
            if (!store.TryConsumeNonce(account.Uid, nonce, expiresAt, readOnly, request.Path.Value ?? string.Empty))
            {
                return (null, "ERR_REPLAYED_SIGNATURE");
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Text.Json.JsonException)
        {
            return (null, "ERR_NONCE_STORAGE");
        }

        return (account, null);
    }

    private static IActionResult? CheckOwnership(ResourceExecutingContext context, Account account)
    {
        foreach (var key in new[] { "characterId", "characterGuid" })
        {
            if (!context.RouteData.Values.TryGetValue(key, out var raw) || !ulong.TryParse(raw?.ToString(), out var id))
            {
                continue;
            }

            var repo = context.HttpContext.RequestServices.GetService<ICharactersRepository>();
            var character = repo?.GetCharacter(id);
            if (character == null || (character.CharacterGuid & 0xffffffffffffff00ul) != (id & 0xffffffffffffff00ul))
            {
                return new ObjectResult(new { code = "ERR_CHARACTER_NOT_FOUND", message = "This character does not exist." }) { StatusCode = 404 };
            }

            if (string.IsNullOrEmpty(character.AccountUid))
            {
                if (!AccountStore.Shared.ClaimUnownedCharacters || repo == null || !repo.SetAccount(character.CharacterGuid, account.Uid))
                {
                    return new ObjectResult(new { code = "ERR_CHARACTER_UNASSIGNED", message = "This character is not assigned to an account." }) { StatusCode = 403 };
                }

                continue;
            }

            if (character.AccountUid != account.Uid)
            {
                return new ObjectResult(new { code = "ERR_NOT_YOUR_CHARACTER", message = "This character belongs to another account." }) { StatusCode = 403 };
            }
        }

        return null;
    }
}

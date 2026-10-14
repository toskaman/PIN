#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WebHost.ClientApi.Services;

/// <summary>
/// Round 7 (2026-09-28): the prod-1962 client's request signature, recovered from FirefallClient.exe
/// (key setup 0x16e49a0, signer 0x16e4d00, HMAC object 0x16ef6d0 = CryptoAPI HMAC-SHA1; see
/// research/testing/ROUND7_ACCOUNTS_ECONOMY_20260928.md).
/// <list type="bullet">
/// <item>uid = Base64(SHA1(lower(email) + "-red5salt-2239nknn234j290j09rjdj28fh8fnj234k"))</item>
/// <item>key = hex(SHA1^200(lower(email) + "-" + password + "-red5salt-7nc9bsj4j734ughb8r8dhb8938h8by987c4f7h47b")), lowercase</item>
/// <item>params = "ver=2&amp;tc={unix}&amp;nonce={16 hex}&amp;uid={urlenc}&amp;host={urlenc}&amp;path={urlenc}&amp;hbody={hex sha1(body)}&amp;cid={character}"</item>
/// <item>header X-Red5-Signature = "Red5 {hex HMAC-SHA1(key, params)} {params} {optional second signature}"</item>
/// </list>
/// The password never reaches the server after account creation: only the derived key is stored.
/// </summary>
public static class Red5Signature
{
    public const string HeaderName = "X-Red5-Signature";

    private const string UidSalt = "-red5salt-2239nknn234j290j09rjdj28fh8fnj234k";
    private const string KeySalt = "-red5salt-7nc9bsj4j734ughb8r8dhb8938h8by987c4f7h47b";

    public static string Uid(string email)
        => Convert.ToBase64String(SHA1.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant() + UidSalt)));

    public static string Key(string email, string password)
    {
        var digest = SHA1.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant() + "-" + password + KeySalt));
        for (int i = 0; i < 199; i++)
        {
            digest = SHA1.HashData(digest);
        }

        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    public static string BodyHash(ReadOnlySpan<byte> body) => Convert.ToHexString(SHA1.HashData(body)).ToLowerInvariant();

    public static string Sign(string key, string parameters)
        => Convert.ToHexString(HMACSHA1.HashData(Encoding.ASCII.GetBytes(key), Encoding.ASCII.GetBytes(parameters))).ToLowerInvariant();

    /// <summary>Builds a header value exactly like the client (tests, tools).</summary>
    public static string BuildHeader(string key, string uid, string host, string path, byte[] body, ulong characterId, long unixTime, string nonce = "0001000200030004")
    {
        var p = $"ver=2&tc={unixTime}&nonce={nonce}&uid={Uri.EscapeDataString(uid)}&host={Uri.EscapeDataString(host)}&path={Uri.EscapeDataString(path)}&hbody={BodyHash(body)}&cid={characterId}";
        return $"Red5 {Sign(key, p)} {p} ";
    }

    public sealed record Parsed(string Signature, string Parameters, IReadOnlyDictionary<string, string> Fields)
    {
        public string Uid => Fields.TryGetValue("uid", out var v) ? v : string.Empty;

        public ulong CharacterId => Fields.TryGetValue("cid", out var v) && ulong.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? c : 0;

        public long Time => Fields.TryGetValue("tc", out var v) && long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : 0;

        public string BodyHash => Fields.TryGetValue("hbody", out var v) ? v : string.Empty;
    }

    public static Parsed? Parse(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        var parts = header.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !parts[0].Equals("Red5", StringComparison.Ordinal))
        {
            return null;
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in parts[2].Split('&'))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0)
            {
                fields[pair[..eq]] = Uri.UnescapeDataString(pair[(eq + 1)..]);
            }
        }

        return new Parsed(parts[1], parts[2], fields);
    }

    public static bool Verify(Parsed parsed, string key)
    {
        var expected = Sign(key, parsed.Parameters);
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parsed.Signature.ToLowerInvariant()));
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Shared.Common.Accounts;

/// <summary>
/// Links authenticated web accounts to UDP Login through its existing Oracle ticket blob. Strict mode validates
/// an opaque ticket and current persisted character ownership. Legacy character/IP grants remain available for
/// compatibility but never authorize a strict UDP Login.
/// </summary>
public static class LoginGrants
{
    public const string FileName = "login_grants.json";

    private const string LockName = "PIN_login_grants_json";

    private static readonly object Gate = new();

    public static TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(30);

    public const string TicketsFileName = "login_tickets.json";
    // Preserve the blob length observed in the prod-1962 physical capture.
    public const int TicketSize = 370;

    /// <summary>Issues an opaque bearer ticket for an authenticated web account. Only its hash is persisted.</summary>
    public static byte[] IssueTicket(string directory, string accountUid, IPAddress? ip, DateTime utcNow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountUid);
        if (ip == null)
        {
            throw new ArgumentException("A client address is required.", nameof(ip));
        }

        lock (Gate)
        using (var fileLock = CrossProcessFileLock.Acquire(LockName))
        {
            if (!fileLock.Acquired)
            {
                throw new IOException("Could not lock login ticket storage.");
            }

            var tickets = LoadTickets(directory);
            foreach (var expired in new List<string>(tickets.Keys))
            {
                if (utcNow - tickets[expired].At > MaxAge)
                {
                    tickets.Remove(expired);
                }
            }

            var ticket = RandomNumberGenerator.GetBytes(TicketSize);
            // prod-1962 checks the R5 envelope marker before attempting a Matrix connection.
            // Set it before hashing so authorization remains bound to the exact transmitted ticket.
            ticket[0] = (byte)'R';
            ticket[1] = (byte)'5';
            tickets.Add(Convert.ToHexString(SHA256.HashData(ticket)), new LoginGrant
            {
                AccountUid = accountUid, Ip = Normalize(ip), At = utcNow
            });
            var path = Path.Combine(directory, TicketsFileName);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(tickets));
            File.Move(path + ".tmp", path, overwrite: true);
            return ticket;
        }
    }

    /// <summary>Retries and reconnects may reuse an unexpired ticket; current character ownership is checked every time.</summary>
    public static bool IsTicketGranted(string? directory, ulong characterGuid, byte[]? ticket, IPAddress? ip, DateTime utcNow)
    {
        if (directory == null || ticket?.Length != TicketSize || ip == null || characterGuid == 0)
        {
            return false;
        }

        lock (Gate)
        using (var fileLock = CrossProcessFileLock.Acquire(LockName))
        {
            if (!fileLock.Acquired)
            {
                throw new IOException("Could not lock login ticket storage.");
            }

            var tickets = LoadTickets(directory);
            if (!tickets.TryGetValue(Convert.ToHexString(SHA256.HashData(ticket)), out var grant) ||
                string.IsNullOrEmpty(grant.AccountUid) || grant.Ip != Normalize(ip) ||
                utcNow < grant.At || utcNow - grant.At > MaxAge)
            {
                return false;
            }

            // Release 2026-10-03: a ban takes effect on the next Login even with an unexpired ticket.
            if (IsAccountBanned(directory, grant.AccountUid))
            {
                return false;
            }

            using var charactersLock = CrossProcessFileLock.Acquire();
            if (!charactersLock.Acquired)
            {
                throw new IOException("Could not lock character ownership storage.");
            }

            var path = Path.Combine(directory, "characters.json");
            if (!File.Exists(path))
            {
                return false;
            }

            using var characters = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var character in characters.RootElement.EnumerateArray())
            {
                if (character.TryGetProperty("CharacterGuid", out var guid) && guid.TryGetUInt64(out var id) &&
                    Key(id) == Key(characterGuid) && character.TryGetProperty("AccountUid", out var owner) &&
                    owner.ValueKind == JsonValueKind.String && owner.GetString() == grant.AccountUid)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private static Dictionary<string, LoginGrant> LoadTickets(string directory)
    {
        var path = Path.Combine(directory, TicketsFileName);
        // Corrupt or inaccessible storage must throw: the HTTP/UDP boundary logs and rejects the request.
        return File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, LoginGrant>>(File.ReadAllText(path))
                ?? throw new JsonException("Null login ticket document.")
            : new Dictionary<string, LoginGrant>();
    }

    public static void Grant(string directory, IEnumerable<ulong> characterGuids, string accountUid, IPAddress? ip, DateTime utcNow)
    {
        lock (Gate)
        using (CrossProcessFileLock.Acquire(LockName))
        {
            var all = Load(directory);
            foreach (var guid in characterGuids)
            {
                all[Key(guid)] = new LoginGrant { AccountUid = accountUid, Ip = Normalize(ip), At = utcNow };
            }

            var path = Path.Combine(directory, FileName);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(all));
            File.Move(path + ".tmp", path, overwrite: true);
        }
    }

    public static bool IsGranted(string? directory, ulong characterGuid, IPAddress? ip, DateTime utcNow)
    {
        if (directory == null)
        {
            return false;
        }

        lock (Gate)
        {
            return Load(directory).TryGetValue(Key(characterGuid), out var g) && g.Ip == Normalize(ip) && utcNow >= g.At && utcNow - g.At <= MaxAge;
        }
    }

    /// <summary>
    /// Release 2026-10-03: true when ServerData/accounts.json marks the account <c>"Banned": true</c>.
    /// A missing file means no ban; unreadable or corrupt storage throws so the caller refuses the request.
    /// </summary>
    public static bool IsAccountBanned(string? directory, string? accountUid)
    {
        if (directory == null || string.IsNullOrEmpty(accountUid))
        {
            return false;
        }

        var path = Path.Combine(directory, "accounts.json");
        if (!File.Exists(path))
        {
            return false;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("Accounts", out var accounts) || accounts.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var account in accounts.EnumerateArray())
        {
            if (account.TryGetProperty("Uid", out var uid) && uid.ValueKind == JsonValueKind.String && uid.GetString() == accountUid)
            {
                return account.TryGetProperty("Banned", out var banned) && banned.ValueKind == JsonValueKind.True;
            }
        }

        return false;
    }

    /// <summary>Release 2026-10-03: persisted owner (account UID) of a character, or null.</summary>
    public static string? GetCharacterAccountUid(string? directory, ulong characterGuid)
    {
        if (directory == null || characterGuid == 0)
        {
            return null;
        }

        var path = Path.Combine(directory, "characters.json");
        if (!File.Exists(path))
        {
            return null;
        }

        using var characters = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var character in characters.RootElement.EnumerateArray())
        {
            if (character.TryGetProperty("CharacterGuid", out var guid) && guid.TryGetUInt64(out var id) && Key(id) == Key(characterGuid))
            {
                return character.TryGetProperty("AccountUid", out var owner) && owner.ValueKind == JsonValueKind.String ? owner.GetString() : null;
            }
        }

        return null;
    }

    /// <summary>True when ServerData/accounts.json selects the strict account mode.</summary>
    public static bool IsStrictMode(string? directory)
    {
        if (directory == null)
        {
            return true;
        }

        try
        {
            var path = Path.Combine(directory, "accounts.json");
            if (!File.Exists(path))
            {
                return true;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return !doc.RootElement.TryGetProperty("Mode", out var mode) || !string.Equals(mode.GetString(), "open", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return true;
        }
    }

    private static string Key(ulong guid) => (guid & 0xffffffffffffff00ul).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Normalize(IPAddress? ip) => ip == null ? string.Empty : (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();

    private static Dictionary<string, LoginGrant> Load(string directory)
    {
        try
        {
            var path = Path.Combine(directory, FileName);
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<Dictionary<string, LoginGrant>>(File.ReadAllText(path)) ?? new();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }

        return new Dictionary<string, LoginGrant>();
    }
}

public sealed class LoginGrant
{
    public string AccountUid { get; set; } = string.Empty;

    public string Ip { get; set; } = string.Empty;

    public DateTime At { get; set; }
}

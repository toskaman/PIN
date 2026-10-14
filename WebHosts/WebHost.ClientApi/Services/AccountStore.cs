#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WebHost.ClientApi.Services;

/// <summary>
/// Round 7 (2026-09-28): player accounts (ServerData/accounts.json). Before this every client logged into the same
/// hardcoded account and saw every character. An account stores the uid and the password-derived signing key
/// (<see cref="Red5Signature"/>), never the password.
/// <para>Mode "open" (default, compatible): a correctly signed request is bound to its account and only sees that
/// account's characters; an unsigned request keeps the old single-user behaviour. Mode "strict" (public server):
/// every request except account creation must carry a valid signature of a known account.</para>
/// </summary>
public sealed class AccountStore
{
    public const string FileName = "accounts.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _gate = new();
    private readonly string? _path;
    private AccountDocument _doc;

    public AccountStore(string? directory)
    {
        _path = directory == null ? null : Path.Combine(directory, FileName);
        _doc = Load();
    }

    public static AccountStore Shared { get; set; } = new(TransactionBridgeClient.ServerDataDirectory);

    // Only an explicit open mode permits unsigned legacy requests. Missing or malformed config must fail closed.
    public bool Strict => !string.Equals(Refresh().Mode, "open", StringComparison.OrdinalIgnoreCase);

    /// <summary>Unowned characters (created before accounts existed) are claimed by the first account that uses them.</summary>
    public bool ClaimUnownedCharacters => Refresh().ClaimUnownedCharacters;

    public string Mode
    {
        get => Refresh().Mode;
        set
        {
            lock (_gate)
            using (var fileLock = global::Shared.Common.CrossProcessFileLock.Acquire("PIN_accounts_json"))
            {
                if (!fileLock.Acquired)
                {
                    throw new IOException("Account storage lock is unavailable.");
                }

                _doc = Load(rejectInvalid: true);
                _doc.Mode = value;
                Save();
            }
        }
    }

    public Account? FindByUid(string uid)
    {
        lock (_gate)
        {
            return Refresh().Accounts.FirstOrDefault(a => a.Uid == uid);
        }
    }

    private AccountDocument Refresh()
    {
        lock (_gate)
        using (var fileLock = global::Shared.Common.CrossProcessFileLock.Acquire("PIN_accounts_json"))
        {
            _doc = fileLock.Acquired ? Load() : new AccountDocument();
            return _doc;
        }
    }

    // Persist nonce admissions so another web host or a restart cannot replay a mutation.
    // Release 2026-10-03: nonces of read-only requests are kept in process memory (shared by every web host of the
    // WebHostManager process, keyed by storage directory). Before, every signed GET rewrote the whole nonce file under
    // a global lock. Mutations still use the durable file and also check this memory (a read nonce cannot be reused
    // for a mutation).
    private static readonly object ReadNonceGate = new();
    private static readonly Dictionary<string, Dictionary<string, long>> ReadNonces = new(StringComparer.OrdinalIgnoreCase);

    // Only hashed account/nonce keys are stored; no credentials or request bodies.
    public bool TryConsumeNonce(string uid, string nonce, long expiresAt, bool readOnly, string route = "")
    {
        if (_path == null)
        {
            throw new IOException("Account nonce storage is unavailable.");
        }

        var memoryKey = Path.GetFullPath(Path.GetDirectoryName(_path)!);
        var hashedNonce = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid + "\n" + nonce)));
        // reads are remembered per route: a signed GET cannot be replayed as a write on the same route, but the client's
        // web frame may share one nonce between a page's GET and a POST to another route
        var readKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid + "\n" + nonce + "\n" + route)));
        lock (ReadNonceGate)
        {
            if (!ReadNonces.TryGetValue(memoryKey, out var seen))
            {
                seen = new Dictionary<string, long>();
                ReadNonces[memoryKey] = seen;
            }

            if (seen.Count >= 4096 && seen.Count % 1024 == 0)
            {
                var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                foreach (var expired in seen.Where(e => e.Value < nowSeconds).Select(e => e.Key).ToList())
                {
                    seen.Remove(expired);
                }
            }

            if (readOnly)
            {
                seen.TryAdd(readKey, expiresAt);
                return true;
            }

            // QA 2026-10-09: keyed by route, so every Red Bean Store purchase is no longer refused with
            // ERR_REPLAYED_SIGNATURE after the page's GET. Writes stay single-use through the persisted store below.
            if (seen.ContainsKey(readKey))
            {
                return false;
            }
        }

        lock (_gate)
        using (var fileLock = global::Shared.Common.CrossProcessFileLock.Acquire("PIN_account_nonces"))
        {
            if (!fileLock.Acquired)
            {
                throw new IOException("Account nonce lock is unavailable.");
            }

            var path = Path.Combine(Path.GetDirectoryName(_path)!, "account-nonces.json");
            var entries = File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(path)) ?? throw new IOException("Invalid account nonce storage.")
                : new Dictionary<string, long>();
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var key in entries.Where(e => e.Value < now).Select(e => e.Key).ToList())
            {
                entries.Remove(key);
            }

            var nonceKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid + "\n" + nonce)));
            if (entries.ContainsKey(nonceKey))
            {
                return readOnly;
            }

            entries.Add(nonceKey, expiresAt);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
                File.Move(temporary, path, true);
            }
            finally
            {
                File.Delete(temporary);
            }

            return true;
        }
    }

    public (Account? Account, string? Error) Create(string? email, string? confirmEmail, string? password, string? confirmPassword)
    {
        email = email?.Trim();
        if (string.IsNullOrEmpty(email) || !email.Contains('@') || email.Length > 254)
        {
            return (null, "ERR_INVALID_EMAIL");
        }

        if (confirmEmail != null && !string.Equals(email, confirmEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return (null, "ERR_EMAIL_MISMATCH");
        }

        if (string.IsNullOrEmpty(password) || password.Length < 6)
        {
            return (null, "ERR_PASSWORD_TOO_SHORT");
        }

        if (confirmPassword != null && password != confirmPassword)
        {
            return (null, "ERR_PASSWORD_MISMATCH");
        }

        var uid = Red5Signature.Uid(email);
        lock (_gate)
        using (var fileLock = global::Shared.Common.CrossProcessFileLock.Acquire("PIN_accounts_json"))
        {
            if (!fileLock.Acquired || _path == null)
            {
                return (null, "ERR_ACCOUNT_STORAGE");
            }

            try
            {
                _doc = Load(rejectInvalid: true);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return (null, "ERR_ACCOUNT_STORAGE");
            }
            if (_doc.Accounts.Any(a => a.Uid == uid))
            {
                return (null, "ERR_ACCOUNT_EXISTS");
            }

            var account = new Account
            {
                Uid = uid,
                Email = email.ToLowerInvariant(),
                Key = Red5Signature.Key(email, password),
                AccountId = BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(uid)), 0) & 0x7fff_ffff_ffff_ffffUL,
                CreatedAt = DateTime.UtcNow,
            };
            _doc.Accounts.Add(account);
            Save();
            return (account, null);
        }
    }

    private AccountDocument Load(bool rejectInvalid = false)
    {
        try
        {
            if (_path != null && File.Exists(_path))
            {
                var document = JsonSerializer.Deserialize<AccountDocument>(File.ReadAllText(_path))
                               ?? throw new JsonException("Invalid account document.");
                // A valid configuration must opt into compatibility explicitly. Missing or
                // unknown mode and a missing account list are strict failures, never open fallbacks.
                document.Accounts ??= [];
                if (!string.Equals(document.Mode, "open", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(document.Mode, "strict", StringComparison.OrdinalIgnoreCase))
                {
                    document.Mode = "strict";
                }

                return document;
            }
        }
        catch (Exception ex) when (!rejectInvalid && ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning("Account configuration could not be read; authentication is closed ({ErrorType}).", ex.GetType().Name);
        }

        return new AccountDocument { Mode = "strict", Accounts = [] };
    }

    private void Save()
    {
        if (_path == null)
        {
            return;
        }

        var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(_doc, JsonOptions));
            File.Move(tmp, _path, overwrite: true);
        }
        finally
        {
            File.Delete(tmp);
        }
    }
}

public sealed class AccountDocument
{
    /// <summary>"open" only when explicitly configured, otherwise "strict".</summary>
    public string Mode { get; set; } = "strict";

    public bool ClaimUnownedCharacters { get; set; } = true;

    public List<Account> Accounts { get; set; } = [];
}

public sealed class Account
{
    public string Uid { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    /// <summary>Password-derived signing key (hex), as computed by the client.</summary>
    public string Key { get; set; } = string.Empty;

    public ulong AccountId { get; set; }

    public bool IsDev { get; set; }

    /// <summary>
    /// Release 2026-10-03: moderation. A banned account is refused on every signed web request (no new Oracle ticket)
    /// and on the next UDP Login. Set it by editing ServerData/accounts.json, then kick the player in game.
    /// </summary>
    public bool Banned { get; set; }

    public DateTime CreatedAt { get; set; }
}

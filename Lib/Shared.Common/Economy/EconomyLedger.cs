#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Shared.Common.Economy;

/// <summary>
/// Round 6 (2026-09-28): per-character economy counters that are not inventory: the Crystite → Credits daily allowance
/// and purchased perk respecs. Stored in <c>ServerData/economy_ledger.json</c> (shared by game server and client API,
/// guarded by a named mutex). When <see cref="Directory"/> is null (tests) the ledger lives in memory only.
/// </summary>
public static class EconomyLedger
{
    public const string FileName = "economy_ledger.json";

    private const string LockName = "PIN_economy_ledger_json";

    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static Dictionary<string, EconomyLedgerEntry> _memory = new();

    /// <summary>ServerData directory; null keeps everything in memory.</summary>
    public static string? Directory { get; set; }

    public static string Today(DateTime utcNow) => utcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Reads a character's entry; <paramref name="directory"/> reads another ServerData folder (web hosts).</summary>
    public static EconomyLedgerEntry Get(ulong characterId, string? directory = null)
    {
        lock (Gate)
        {
            var all = Load(directory ?? Directory);
            return all.TryGetValue(Key(characterId), out var entry) ? entry : new EconomyLedgerEntry();
        }
    }

    /// <summary>Applies <paramref name="change"/> to the character's entry and saves; returns the updated entry.</summary>
    public static EconomyLedgerEntry Update(ulong characterId, Action<EconomyLedgerEntry> change)
    {
        lock (Gate)
        {
            using var fileLock = Directory != null ? CrossProcessFileLock.Acquire(LockName) : null;
            var all = Load(Directory);
            if (!all.TryGetValue(Key(characterId), out var entry))
            {
                all[Key(characterId)] = entry = new EconomyLedgerEntry();
            }

            change(entry);
            Save(all);
            return entry;
        }
    }

    /// <summary>Credits still convertible today (the day rolls over at 00:00 UTC, as CurrencyExchange.lua's timer does).</summary>
    /// <summary>Free perk respecs every character starts with (value served by GET garage_slots/{id}/perks since round 6).</summary>
    public const uint BasePerkRespecs = 45;

    /// <summary>Perk lock-in cooldown (PerkSelection.lua <c>SetLockinTimer(86400)</c>).</summary>
    public const long PerkLockInSeconds = 86400;

    /// <summary>Respecs still available: the base allowance plus purchases minus lock-ins that spent one.</summary>
    public static uint RemainingPerkRespecs(EconomyLedgerEntry entry)
        => (uint)Math.Max(0, (long)BasePerkRespecs + entry.PerkRespecsPurchased - entry.PerkRespecsUsed);

    /// <summary>Seconds left on a loadout's 24 h lock-in timer (0 when it can be locked in for free).</summary>
    public static uint PerkLockRemainingSeconds(EconomyLedgerEntry entry, int loadoutId, DateTime utcNow)
    {
        if (!entry.PerkLockIns.TryGetValue(loadoutId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var last))
        {
            return 0;
        }

        long left = last + PerkLockInSeconds - UnixSeconds(utcNow);
        return left > 0 ? (uint)Math.Min(left, PerkLockInSeconds) : 0u;
    }

    public static long UnixSeconds(DateTime utcNow) => new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)).ToUnixTimeSeconds();

    public static uint RemainingCredits(EconomyLedgerEntry entry, DateTime utcNow)
        => entry.Day == Today(utcNow) ? (uint)Math.Max(0, (long)StoreCatalog.DailyCreditLimit - entry.CreditsConverted) : StoreCatalog.DailyCreditLimit;

    /// <summary>Test hook: forget in-memory data.</summary>
    public static void ResetMemory()
    {
        lock (Gate)
        {
            _memory = new Dictionary<string, EconomyLedgerEntry>();
        }
    }

    private static string Key(ulong characterId) => (characterId & 0xffffffffffffff00ul).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, EconomyLedgerEntry> Load(string? directory)
    {
        if (directory == null)
        {
            return _memory;
        }

        var path = Path.Combine(directory, FileName);
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<Dictionary<string, EconomyLedgerEntry>>(File.ReadAllText(path)) ?? new();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }

        return new Dictionary<string, EconomyLedgerEntry>();
    }

    private static void Save(Dictionary<string, EconomyLedgerEntry> all)
    {
        if (Directory == null)
        {
            _memory = all;
            return;
        }

        var path = Path.Combine(Directory, FileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(all, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }
}

public sealed class EconomyLedgerEntry
{
    /// <summary>UTC day (yyyy-MM-dd) that <see cref="CreditsConverted"/> belongs to.</summary>
    public string Day { get; set; } = string.Empty;

    public uint CreditsConverted { get; set; }

    public uint PerkRespecsPurchased { get; set; }

    /// <summary>Round 8: perk respecs consumed by lock-ins (PerkSelection.lua spends one per lock-in while any remain).</summary>
    public uint PerkRespecsUsed { get; set; }

    /// <summary>Round 8: last perk lock-in per loadout id (Unix seconds, UTC); drives the 24 h lock-in timer.</summary>
    public Dictionary<string, long> PerkLockIns { get; set; } = new();

    /// <summary>Round 8: achievement counters (see GameServer AchievementTracker), keyed by counter name.</summary>
    public Dictionary<string, uint> AchievementCounters { get; set; } = new();

    /// <summary>Round 9: UTC day (yyyy-MM-dd) of the current daily challenge set.</summary>
    public string DailyChallengeDay { get; set; } = string.Empty;
}

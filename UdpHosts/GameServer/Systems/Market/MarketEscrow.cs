#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GameServer.Systems.Market;

/// <summary>QA 2026-10-09: keeps a listed unique item (durability, modules) while it is on the market, so cancelling
/// the listing or buying it hands over the same item instead of a fresh one. Stored in ServerData/market_escrow.json.</summary>
public static class MarketEscrow
{
    public sealed class Entry
    {
        public uint SdbId { get; set; }
        public uint Durability { get; set; }
        public uint[] Modules { get; set; } = [];
    }

    private static readonly object Gate = new();
    private static Dictionary<ulong, Entry>? _entries;

    private static string? FilePath
        => Shared.Common.Economy.EconomyLedger.Directory is { } dir ? Path.Combine(dir, "market_escrow.json") : null;

    private static Dictionary<ulong, Entry> Load()
    {
        if (_entries != null)
        {
            return _entries;
        }

        _entries = new();
        try
        {
            var path = FilePath;
            if (path != null && File.Exists(path))
            {
                _entries = JsonSerializer.Deserialize<Dictionary<ulong, Entry>>(File.ReadAllText(path)) ?? new();
            }
        }
        catch (Exception)
        {
        }

        return _entries;
    }

    private static void Save()
    {
        try
        {
            var path = FilePath;
            if (path != null)
            {
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_entries));
                File.Move(path + ".tmp", path, true);
            }
        }
        catch (Exception)
        {
        }
    }

    public static void Put(ulong guid, uint sdbId, uint durability, uint[]? modules)
    {
        lock (Gate)
        {
            Load()[guid] = new Entry { SdbId = sdbId, Durability = durability, Modules = modules ?? [] };
            Save();
        }
    }

    public static Entry? Take(ulong guid)
    {
        lock (Gate)
        {
            if (Load().Remove(guid, out var entry))
            {
                Save();
                return entry;
            }

            return null;
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GameServer.Systems.TestDrive;

/// <summary>One entry of the unified client/server timeline.</summary>
internal sealed class TimelineEntry
{
    /// <summary>Strictly increasing sequence number (never reused while the hub runs).</summary>
    public long Seq { get; init; }

    /// <summary>Server wall clock, Unix milliseconds.</summary>
    public long UnixMs { get; init; }

    /// <summary>Server monotonic clock in milliseconds since hub start (use this for durations).</summary>
    public double MonoMs { get; init; }

    /// <summary><c>client</c>, <c>server</c>, <c>wire</c>, <c>fixture</c>, <c>hub</c> or <c>mark</c>.</summary>
    public string Source { get; init; } = "hub";

    /// <summary>Event kind, e.g. <c>event:ON_ABILITY_USED</c>, <c>bus:EntityDamagedEvent</c>, <c>s2c:msg</c>.</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>Character guid with the low byte masked (0 when not tied to a character).</summary>
    public ulong Character { get; init; }

    /// <summary>Largest payload kept per entry. 2026-10-04: full JsonNode trees of wire messages (inventory packets with
    /// thousands of rows) in a 250k ring made the GameServer grow to ~10 GB during the exhaustive sweeps.</summary>
    public const int MaxDataChars = 4096;

    private readonly string? _json;

    /// <summary>Payload, stored as compact JSON text (parsed on read) and capped at <see cref="MaxDataChars"/>.</summary>
    public JsonNode? Data
    {
        get => _json == null ? null : JsonNode.Parse(_json);
        init => _json = Compact(value);
    }

    private static string? Compact(JsonNode? value)
    {
        if (value == null)
        {
            return null;
        }

        var text = value.ToJsonString();
        if (text.Length <= MaxDataChars)
        {
            return text;
        }

        var full = Spill(text);

        // Keep the scalar fields (kind, entity, op, ...) and replace the bulky ones by their size.
        if (value is JsonObject obj)
        {
            var slim = new JsonObject();
            if (full != null)
            {
                slim["full"] = full;
            }

            foreach (var (key, node) in obj)
            {
                var part = node?.ToJsonString() ?? "null";
                slim[key] = part.Length <= 512 ? node?.DeepClone() : JsonValue.Create($"<{part.Length} chars truncated>");
            }

            slim["truncated"] = text.Length;
            var slimText = slim.ToJsonString();
            if (slimText.Length <= MaxDataChars)
            {
                return slimText;
            }
        }

        var head = new JsonObject { ["truncated"] = text.Length, ["head"] = text[..1024] };
        if (full != null)
        {
            head["full"] = full;
        }

        return head.ToJsonString();
    }

    /// <summary>Full payloads kept on disk (newest first deleted last).</summary>
    public const int MaxSpillFiles = 2000;

    private static readonly object SpillGate = new();
    private static readonly System.Collections.Generic.Queue<string> SpillFiles = new();
    private static long _spillSeq;

    /// <summary>
    /// Round 31: the ring keeps at most <see cref="MaxDataChars"/> per entry (memory), which made large payloads
    /// (inventory, mission state) unrecoverable. The full text is written to <c>testdrive_spill/</c> next to the
    /// server, the newest <see cref="MaxSpillFiles"/> files are kept, and the entry carries the path in <c>full</c>.
    /// Never throws: on any I/O failure the entry is simply truncated as before.
    /// </summary>
    private static string? Spill(string text)
    {
        try
        {
            var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "testdrive_spill");
            lock (SpillGate)
            {
                if (_spillSeq == 0 && System.IO.Directory.Exists(dir))
                {
                    // files left by earlier runs count towards the cap
                    foreach (var old in System.IO.Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
                    {
                        SpillFiles.Enqueue(old);
                    }
                }

                System.IO.Directory.CreateDirectory(dir);
                var path = System.IO.Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMddTHHmmss}_{++_spillSeq:D8}.json");
                System.IO.File.WriteAllText(path, text);
                SpillFiles.Enqueue(path);
                while (SpillFiles.Count > MaxSpillFiles)
                {
                    try
                    {
                        System.IO.File.Delete(SpillFiles.Dequeue());
                    }
                    catch (System.IO.IOException)
                    {
                        // a reader holds it; it is left behind
                    }
                }

                return path;
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["seq"] = Seq,
            ["t"] = UnixMs,
            ["mono"] = Math.Round(MonoMs, 3),
            ["src"] = Source,
            ["kind"] = Kind,
        };
        if (Character != 0)
        {
            o["char"] = Character.ToString();
        }

        if (Data != null)
        {
            o["data"] = Data.DeepClone();
        }

        return o;
    }
}

/// <summary>Filter applied when reading the timeline.</summary>
internal sealed record TimelineFilter(string[]? Sources = null, string[]? KindPrefixes = null, ulong Character = 0)
{
    public bool Matches(TimelineEntry e)
    {
        if (Sources is { Length: > 0 } && Array.IndexOf(Sources, e.Source) < 0)
        {
            return false;
        }

        if (Character != 0 && e.Character != 0 && e.Character != Character)
        {
            return false;
        }

        if (KindPrefixes is { Length: > 0 })
        {
            foreach (var p in KindPrefixes)
            {
                if (e.Kind.StartsWith(p, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        return true;
    }
}

/// <summary>
/// Bounded, thread-safe ring buffer of <see cref="TimelineEntry"/> with long-poll support. This is the single place
/// where what the client observed and what the server did are interleaved in one order, which is what makes tandem
/// (dual-sided) assertions possible.
/// </summary>
internal sealed class TestDriveTimeline
{
    private readonly object _lock = new();
    private readonly TimelineEntry?[] _ring;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _nextSeq = 1;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TestDriveTimeline(int capacity = 100_000)
    {
        // PIN_TESTDRIVE_TIMELINE overrides the number of entries kept (the orchestrator reads continuously anyway).
        if (int.TryParse(Environment.GetEnvironmentVariable("PIN_TESTDRIVE_TIMELINE"), out var configured) && configured > 0)
        {
            capacity = configured;
        }

        _ring = new TimelineEntry?[Math.Max(16, capacity)];
    }

    public long LastSeq
    {
        get
        {
            lock (_lock)
            {
                return _nextSeq - 1;
            }
        }
    }

    public double NowMono => _clock.Elapsed.TotalMilliseconds;

    /// <summary>Oldest sequence number still held (entries before it were overwritten).</summary>
    public long FirstAvailableSeq
    {
        get
        {
            lock (_lock)
            {
                return Math.Max(1, _nextSeq - _ring.Length);
            }
        }
    }

    public TimelineEntry Append(string source, string kind, ulong character, JsonNode? data)
    {
        TaskCompletionSource toSignal;
        TimelineEntry entry;
        lock (_lock)
        {
            entry = new TimelineEntry
            {
                Seq = _nextSeq,
                UnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MonoMs = _clock.Elapsed.TotalMilliseconds,
                Source = source,
                Kind = kind,
                Character = character & 0xffffffffffffff00ul,
                Data = data,
            };
            _ring[_nextSeq % _ring.Length] = entry;
            _nextSeq++;
            toSignal = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        toSignal.TrySetResult();
        return entry;
    }

    /// <summary>Entries with <c>Seq &gt; since</c> matching <paramref name="filter"/>, oldest first.</summary>
    public List<TimelineEntry> Read(long since, int limit, TimelineFilter? filter, out long lastScanned, out bool truncated)
    {
        var result = new List<TimelineEntry>();
        lock (_lock)
        {
            var first = Math.Max(1, _nextSeq - _ring.Length);
            truncated = since + 1 < first;
            var start = Math.Max(since + 1, first);
            lastScanned = since;
            for (var s = start; s < _nextSeq; s++)
            {
                var e = _ring[s % _ring.Length];
                lastScanned = s;
                if (e == null || e.Seq != s)
                {
                    continue;
                }

                if (filter == null || filter.Matches(e))
                {
                    result.Add(e);
                    if (result.Count >= limit)
                    {
                        break;
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Like <see cref="Read"/> but waits up to <paramref name="wait"/> for at least one matching entry.</summary>
    public async Task<(List<TimelineEntry> Entries, long LastScanned, bool Truncated)> ReadAsync(long since, int limit, TimelineFilter? filter, TimeSpan wait, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + wait;
        var cursor = since;
        var truncatedAny = false;
        while (true)
        {
            Task changed;
            lock (_lock)
            {
                changed = _changed.Task;
            }

            var entries = Read(cursor, limit, filter, out var last, out var truncated);
            truncatedAny |= truncated;
            if (entries.Count > 0)
            {
                return (entries, entries.Count >= limit ? entries[^1].Seq : last, truncatedAny);
            }

            cursor = last;
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return (entries, cursor, truncatedAny);
            }

            try
            {
                await changed.WaitAsync(remaining, ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return ([], cursor, truncatedAny);
            }
        }
    }
}

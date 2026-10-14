using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Serilog;

namespace GameServer.Forensics;

// ─────────────────────────────────────────────────────────────────────────────
// TRACE IDENTITY  (§5 Global Trace Architecture)
// ─────────────────────────────────────────────────────────────────────────────

public sealed record TraceId(string Value)
{
    public static TraceId New() => new($"TRACE-{Guid.NewGuid().ToString("N")[..8].ToUpper()}");
    public override string ToString() => Value;
}

public sealed record SessionId(string Value)
{
    public static SessionId New() => new($"SESSION-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}");
    public override string ToString() => Value;
}

public sealed record TestId(string Value)
{
    public static TestId New(string label) => new($"{label.ToUpper()}-{DateTime.UtcNow:HHmmss}");
    public override string ToString() => Value;
}

public sealed record StepId(string Value)
{
    private static int _counter = 0;
    public static StepId Next() => new($"STEP-{Interlocked.Increment(ref _counter):D4}");
    public override string ToString() => Value;
}

// ─────────────────────────────────────────────────────────────────────────────
// SEVERITY LEVELS
// ─────────────────────────────────────────────────────────────────────────────

public enum ForensicSeverity { Debug, Info, Warning, Error, Critical }

// ─────────────────────────────────────────────────────────────────────────────
// FORENSIC EVENT  (one record in the flight recorder ring buffer)
// ─────────────────────────────────────────────────────────────────────────────

public sealed class ForensicEvent
{
    public long TimestampMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public SessionId? Session { get; init; }
    public TraceId? Trace { get; init; }
    public StepId? Step { get; init; }
    public string Subsystem { get; init; } = "Unknown";
    public ForensicSeverity Severity { get; init; } = ForensicSeverity.Info;
    public string Event { get; init; } = string.Empty;
    public ulong PlayerId { get; init; }
    public ulong CharacterId { get; init; }
    public uint ZoneId { get; init; }
    public Dictionary<string, object?>? Data { get; init; }

    public string TimestampFormatted =>
        DateTimeOffset.FromUnixTimeMilliseconds(TimestampMs).ToString("HH:mm:ss.fff");
}

// ─────────────────────────────────────────────────────────────────────────────
// FLIGHT RECORDER  (§7 — bounded rolling ring buffer, last N events)
// ─────────────────────────────────────────────────────────────────────────────

public sealed class FlightRecorder
{
    private readonly int _capacity;
    private readonly ForensicEvent[] _ring;
    private int _head = 0;
    private int _count = 0;
    private readonly object _lock = new();

    public FlightRecorder(int capacity = 1000)
    {
        _capacity = capacity;
        _ring = new ForensicEvent[capacity];
    }

    public void Record(ForensicEvent evt)
    {
        lock (_lock)
        {
            _ring[_head] = evt;
            _head = (_head + 1) % _capacity;
            if (_count < _capacity) _count++;
        }
    }

    /// <summary>Returns the last N events in chronological order.</summary>
    public IReadOnlyList<ForensicEvent> GetLast(int n = 500)
    {
        lock (_lock)
        {
            var take = Math.Min(n, _count);
            var result = new List<ForensicEvent>(take);
            var start = (_head - take + _capacity) % _capacity;
            for (var i = 0; i < take; i++)
            {
                var evt = _ring[(start + i) % _capacity];
                if (evt != null) result.Add(evt);
            }
            return result;
        }
    }

    /// <summary>Returns all events since the specified step (inclusive).</summary>
    public IReadOnlyList<ForensicEvent> GetSince(StepId step)
    {
        var all = GetLast(_capacity);
        var result = new List<ForensicEvent>();
        bool found = false;
        foreach (var e in all)
        {
            if (!found && e.Step?.Value == step.Value) found = true;
            if (found) result.Add(e);
        }
        return result;
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// STATE SNAPSHOT  (§9 — semantic state before/after every micro-test)
// ─────────────────────────────────────────────────────────────────────────────

public sealed class PlayerSnapshot
{
    public long TimestampMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public ulong PlayerId { get; init; }
    public ulong CharacterId { get; init; }
    public uint ZoneId { get; init; }
    public Vector3 Position { get; init; }
    public Vector3 Velocity { get; init; }
    public string MovementState { get; init; } = "Unknown";
    public bool Alive { get; init; }
    public bool GliderActive { get; init; }
    public uint GliderProfileId { get; init; }
    public bool MovementPermission { get; init; }
    public bool GliderPermission { get; init; }
    public bool JetpackPermission { get; init; }
    public int CurrentHealth { get; init; }
    public int MaxHealth { get; init; }
    public string MissionState { get; init; } = "Unknown";
    public uint ActiveMissionId { get; init; }
    public bool IsAirborne { get; init; }
    public string PlayerStatus { get; init; } = "Unknown";
}

public sealed class ZoneSnapshot
{
    public long TimestampMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public uint ZoneId { get; init; }
    public string ZoneName { get; init; } = "Unknown";
    public int EntityCount { get; init; }
    public int NpcCount { get; init; }
    public int EnemyCount { get; init; }
    public int SpawnerCount { get; init; }
    public int InteractiveCount { get; init; }
    public int PlayerCount { get; init; }
}

public sealed class StateDiff
{
    public PlayerSnapshot? Before { get; init; }
    public PlayerSnapshot? After { get; init; }
    public List<string> Changes { get; } = [];

    public static StateDiff Compute(PlayerSnapshot? before, PlayerSnapshot? after)
    {
        var diff = new StateDiff { Before = before, After = after };
        if (before == null || after == null) return diff;

        if (before.MovementState != after.MovementState)
            diff.Changes.Add($"movementState: {before.MovementState} → {after.MovementState}");
        if (before.Alive != after.Alive)
            diff.Changes.Add($"alive: {before.Alive} → {after.Alive}");
        if (before.GliderActive != after.GliderActive)
            diff.Changes.Add($"gliderActive: {before.GliderActive} → {after.GliderActive}");
        if (before.GliderProfileId != after.GliderProfileId)
            diff.Changes.Add($"gliderProfileId: {before.GliderProfileId} → {after.GliderProfileId}");
        if (before.MovementPermission != after.MovementPermission)
            diff.Changes.Add($"movementPermission: {before.MovementPermission} → {after.MovementPermission}");
        if (before.GliderPermission != after.GliderPermission)
            diff.Changes.Add($"gliderPermission: {before.GliderPermission} → {after.GliderPermission}");
        if (before.JetpackPermission != after.JetpackPermission)
            diff.Changes.Add($"jetpackPermission: {before.JetpackPermission} → {after.JetpackPermission}");
        if (before.IsAirborne != after.IsAirborne)
            diff.Changes.Add($"isAirborne: {before.IsAirborne} → {after.IsAirborne}");
        if (Math.Abs(before.CurrentHealth - after.CurrentHealth) > 0)
            diff.Changes.Add($"health: {before.CurrentHealth:F0} → {after.CurrentHealth:F0}");
        if (before.ActiveMissionId != after.ActiveMissionId)
            diff.Changes.Add($"activeMission: {before.ActiveMissionId} → {after.ActiveMissionId}");
        if (before.PlayerStatus != after.PlayerStatus)
            diff.Changes.Add($"playerStatus: {before.PlayerStatus} → {after.PlayerStatus}");

        return diff;
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// INVARIANT ENGINE  (§36)
// ─────────────────────────────────────────────────────────────────────────────

public enum InvariantResult { Pass, Fail, Skip }

public sealed class InvariantViolation
{
    public string Rule { get; init; } = string.Empty;
    public string Expected { get; init; } = string.Empty;
    public string Actual { get; init; } = string.Empty;
    public TraceId? Trace { get; init; }
    public StepId? Step { get; init; }
    public long TimestampMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class InvariantEngine
{
    private readonly List<InvariantViolation> _violations = [];
    private readonly object _lock = new();

    public IReadOnlyList<InvariantViolation> Violations
    {
        get { lock (_lock) return _violations.AsReadOnly(); }
    }

    public InvariantResult Check(
        string rule,
        bool condition,
        string expected,
        string actual,
        TraceId? trace = null,
        StepId? step = null)
    {
        if (condition) return InvariantResult.Pass;

        var violation = new InvariantViolation
        {
            Rule = rule,
            Expected = expected,
            Actual = actual,
            Trace = trace,
            Step = step
        };

        lock (_lock) _violations.Add(violation);

        Log.Warning("[INVARIANT FAIL] Rule={Rule} Expected={Expected} Actual={Actual} Trace={Trace}",
            rule, expected, actual, trace?.Value ?? "none");

        return InvariantResult.Fail;
    }

    /// <summary>Checks core player invariants against a snapshot.</summary>
    public void CheckPlayerInvariants(PlayerSnapshot snap, TraceId? trace = null, StepId? step = null)
    {
        // IF player is Playing THEN movement permission must be true
        if (snap.PlayerStatus == "Playing" && snap.Alive)
        {
            Check("PLAYING_PLAYER_HAS_MOVEMENT",
                snap.MovementPermission,
                "movementPermission=true",
                $"movementPermission={snap.MovementPermission}",
                trace, step);
        }

        // IF glider is NOT active THEN glider lock must be false
        if (!snap.GliderActive && snap.GliderProfileId == 0)
        {
            Check("GLIDER_INACTIVE_NO_PERMISSION",
                !snap.GliderPermission || snap.MovementPermission,
                "if glider inactive then movement must be enabled",
                $"gliderPermission={snap.GliderPermission} movementPermission={snap.MovementPermission}",
                trace, step);
        }

        // Health must be non-negative
        Check("HEALTH_NON_NEGATIVE",
            snap.CurrentHealth >= 0,
            "health >= 0",
            $"health={snap.CurrentHealth}",
            trace, step);
    }

    public void Clear()
    {
        lock (_lock) _violations.Clear();
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// BUG REPORT PACKAGE  (§8 — automatic failure package)
// ─────────────────────────────────────────────────────────────────────────────

public sealed class BugReport
{
    public string BugId { get; init; } = $"BUG-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
    public long TimestampMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public TraceId? Trace { get; init; }
    public StepId? Step { get; init; }
    public SessionId? Session { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string RootCauseCategory { get; init; } = "UNKNOWN";
    public string FirstDivergence { get; init; } = string.Empty;
    public PlayerSnapshot? PlayerBefore { get; init; }
    public PlayerSnapshot? PlayerAfter { get; init; }
    public StateDiff? StateDiff { get; init; }
    public ZoneSnapshot? ZoneBefore { get; init; }
    public List<InvariantViolation> InvariantViolations { get; init; } = [];
    public List<ForensicEvent> FlightRecorder { get; init; } = [];
    public List<string> ClientLogExcerpt { get; init; } = [];
    public List<string> ServerLogExcerpt { get; init; } = [];

    /// <summary>Writes the bug package to forensics/bugs/{BugId}/</summary>
    public void Save(string baseDir = "forensics/bugs")
    {
        var dir = Path.Combine(baseDir, BugId);
        Directory.CreateDirectory(dir);

        var opts = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        // report.json
        File.WriteAllText(Path.Combine(dir, "report.json"),
            JsonSerializer.Serialize(this, opts));

        // report.md (human-readable)
        File.WriteAllText(Path.Combine(dir, "report.md"), ToMarkdown());

        // state files
        if (PlayerBefore != null)
            File.WriteAllText(Path.Combine(dir, "player_state_before.json"),
                JsonSerializer.Serialize(PlayerBefore, opts));
        if (PlayerAfter != null)
            File.WriteAllText(Path.Combine(dir, "player_state_after.json"),
                JsonSerializer.Serialize(PlayerAfter, opts));
        if (StateDiff != null)
            File.WriteAllText(Path.Combine(dir, "state_diff.json"),
                JsonSerializer.Serialize(StateDiff, opts));
        if (ZoneBefore != null)
            File.WriteAllText(Path.Combine(dir, "zone_snapshot.json"),
                JsonSerializer.Serialize(ZoneBefore, opts));

        // trace
        if (FlightRecorder.Count > 0)
            File.WriteAllText(Path.Combine(dir, "flight_recorder.json"),
                JsonSerializer.Serialize(FlightRecorder, opts));

        if (InvariantViolations.Count > 0)
            File.WriteAllText(Path.Combine(dir, "invariant_violations.json"),
                JsonSerializer.Serialize(InvariantViolations, opts));

        Log.Warning("[FORENSICS] Bug package saved → {Dir}", dir);
    }

    private string ToMarkdown()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# {BugId}");
        sb.AppendLine();
        sb.AppendLine($"**Title**: {Title}");
        sb.AppendLine($"**Timestamp**: {DateTimeOffset.FromUnixTimeMilliseconds(TimestampMs):yyyy-MM-dd HH:mm:ss.fff} UTC");
        sb.AppendLine($"**Session**: {Session?.Value ?? "N/A"}");
        sb.AppendLine($"**Trace**: {Trace?.Value ?? "N/A"}");
        sb.AppendLine($"**Step**: {Step?.Value ?? "N/A"}");
        sb.AppendLine($"**Root Cause Category**: `{RootCauseCategory}`");
        sb.AppendLine();
        sb.AppendLine("## Description");
        sb.AppendLine(Description);
        sb.AppendLine();
        sb.AppendLine("## First Divergence");
        sb.AppendLine(string.IsNullOrEmpty(FirstDivergence) ? "_Not identified_" : FirstDivergence);
        sb.AppendLine();

        if (StateDiff?.Changes.Count > 0)
        {
            sb.AppendLine("## State Changes");
            foreach (var c in StateDiff.Changes)
                sb.AppendLine($"- {c}");
            sb.AppendLine();
        }

        if (InvariantViolations.Count > 0)
        {
            sb.AppendLine("## Invariant Violations");
            foreach (var v in InvariantViolations)
                sb.AppendLine($"- **{v.Rule}**: expected `{v.Expected}` got `{v.Actual}`");
            sb.AppendLine();
        }

        if (FlightRecorder.Count > 0)
        {
            sb.AppendLine($"## Flight Recorder ({FlightRecorder.Count} events)");
            sb.AppendLine("```");
            foreach (var e in FlightRecorder)
                sb.AppendLine($"{e.TimestampFormatted} [{e.Severity}] [{e.Subsystem}] {e.Event}");
            sb.AppendLine("```");
        }

        return sb.ToString();
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// LOG ANOMALY CLASSIFIER  (§76–78 warning triage)
// ─────────────────────────────────────────────────────────────────────────────

public enum LogAnomalyClass
{
    Expected,
    Benign,
    Defect,
    Unknown
}

public sealed class LogAnomaly
{
    public string Pattern { get; init; } = string.Empty;
    public LogAnomalyClass Classification { get; init; }
    public string Reason { get; init; } = string.Empty;
}

// ─────────────────────────────────────────────────────────────────────────────
// ROOT CAUSE CATEGORIES  (§68)
// ─────────────────────────────────────────────────────────────────────────────

public static class RootCauseCategory
{
    public const string ReferenceData = "REFERENCE_DATA";
    public const string GameData = "GAME_DATA";
    public const string ServerPlayer = "SERVER_PLAYER";
    public const string ServerWorld = "SERVER_WORLD";
    public const string ServerNpc = "SERVER_NPC";
    public const string ServerAi = "SERVER_AI";
    public const string ServerMission = "SERVER_MISSION";
    public const string ServerCombat = "SERVER_COMBAT";
    public const string ServerInventory = "SERVER_INVENTORY";
    public const string Network = "NETWORK";
    public const string ClientInput = "CLIENT_INPUT";
    public const string ClientPhysics = "CLIENT_PHYSICS";
    public const string ClientRender = "CLIENT_RENDER";
    public const string Desync = "DESYNC";
    public const string Database = "DATABASE";
    public const string RaceCondition = "RACE_CONDITION";
    public const string Unknown = "UNKNOWN";
}

// ─────────────────────────────────────────────────────────────────────────────
// FORENSIC DEBUGGER SERVICE  (§4 — the main entry point)
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Firefall Forensic Debugger 2.0
///
/// Provides observability for the Firefall reconstruction server.
/// DEVELOPMENT/TEST ONLY. Non-intrusive, disableable, bounded, low overhead when disabled.
/// Does NOT change gameplay behavior.
/// </summary>
public sealed class ForensicDebugger
{
    private static readonly Lazy<ForensicDebugger> _instance =
        new(() => new ForensicDebugger());

    public static ForensicDebugger Instance => _instance.Value;

    public bool Enabled { get; set; } = false;

    public SessionId CurrentSession { get; private set; } = SessionId.New();
    public FlightRecorder FlightRecorder { get; } = new(capacity: 2000);
    public InvariantEngine Invariants { get; } = new();

    private readonly string _bugOutputDir;
    private readonly ILogger _log = Log.ForContext<ForensicDebugger>();

    private ForensicDebugger()
    {
        _bugOutputDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "forensics", "bugs");
    }

    // ── Session management ───────────────────────────────────────────────────

    public void StartSession(string? label = null)
    {
        CurrentSession = SessionId.New();
        Enabled = true;
        _log.Information("[FORENSICS] Session started: {Session}", CurrentSession.Value);
    }

    public void EndSession()
    {
        Enabled = false;
        _log.Information("[FORENSICS] Session ended: {Session}", CurrentSession.Value);
    }

    // ── Event recording ──────────────────────────────────────────────────────

    public void Record(
        string subsystem,
        string eventName,
        ForensicSeverity severity = ForensicSeverity.Info,
        ulong playerId = 0,
        ulong characterId = 0,
        uint zoneId = 0,
        TraceId? trace = null,
        StepId? step = null,
        Dictionary<string, object?>? data = null)
    {
        if (!Enabled) return;

        FlightRecorder.Record(new ForensicEvent
        {
            Session = CurrentSession,
            Trace = trace,
            Step = step,
            Subsystem = subsystem,
            Severity = severity,
            Event = eventName,
            PlayerId = playerId,
            CharacterId = characterId,
            ZoneId = zoneId,
            Data = data
        });
    }

    // ── Step execution helpers  (§87 micro-test pipeline) ───────────────────

    public StepId BeginStep(string label, TraceId? trace = null, ulong playerId = 0)
    {
        var step = StepId.Next();
        if (!Enabled) return step;

        Record("TestPipeline", $"STEP BEGIN: {label}",
            ForensicSeverity.Info, playerId, trace: trace, step: step);
        return step;
    }

    public void EndStep(StepId step, bool passed, string? failReason = null, TraceId? trace = null)
    {
        if (!Enabled) return;

        var outcome = passed ? "PASS" : "FAIL";
        var msg = passed ? $"STEP END: {outcome}" : $"STEP END: {outcome} — {failReason}";
        Record("TestPipeline", msg,
            passed ? ForensicSeverity.Info : ForensicSeverity.Error,
            trace: trace, step: step);
    }

    // ── Failure package capture  (§8, §65) ──────────────────────────────────

    public void CaptureFailure(
        string title,
        string description,
        string rootCauseCategory,
        string firstDivergence,
        PlayerSnapshot? playerBefore,
        PlayerSnapshot? playerAfter,
        ZoneSnapshot? zoneBefore,
        TraceId? trace = null,
        StepId? step = null)
    {
        if (!Enabled) return;

        var diff = StateDiff.Compute(playerBefore, playerAfter);
        var recentEvents = FlightRecorder.GetLast(500);

        var report = new BugReport
        {
            Trace = trace,
            Step = step,
            Session = CurrentSession,
            Title = title,
            Description = description,
            RootCauseCategory = rootCauseCategory,
            FirstDivergence = firstDivergence,
            PlayerBefore = playerBefore,
            PlayerAfter = playerAfter,
            StateDiff = diff,
            ZoneBefore = zoneBefore,
            InvariantViolations = [.. Invariants.Violations],
            FlightRecorder = [.. recentEvents]
        };

        report.Save(_bugOutputDir);
    }

    // ── Explain helpers (§71–73) ─────────────────────────────────────────────

    public string ExplainMovementFailure(PlayerSnapshot snap)
    {
        if (snap.MovementPermission)
            return "Movement is enabled — no lock detected.";

        if (snap.GliderActive || snap.GliderProfileId != 0)
            return $"STALE GLIDER LOCK: gliderActive={snap.GliderActive} profileId={snap.GliderProfileId}. " +
                   "GliderController may not have released lock after landing.";

        return $"Movement disabled. gliderActive={snap.GliderActive} gliderPerm={snap.GliderPermission} " +
               $"movementPerm={snap.MovementPermission}. Cause unknown — check flight recorder.";
    }

    public string ExplainGliderFailure(PlayerSnapshot before, PlayerSnapshot after)
    {
        if (before.GliderActive && !after.GliderActive && !after.MovementPermission)
            return "GLIDER LOCK STALE: glider deactivated but movement permission still false. " +
                   "Root cause: SetGliderParametersCommand.Reset() may not have been called, or " +
                   "MovementRelay landing detection did not trigger.";

        if (!before.GliderActive && after.GliderActive && !after.MovementPermission)
            return "GLIDER LAUNCHED but movement disabled simultaneously — unexpected state.";

        return $"Glider state transition: active {before.GliderActive}→{after.GliderActive}, " +
               $"movement {before.MovementPermission}→{after.MovementPermission}.";
    }
}

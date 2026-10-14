#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GameServer.Systems.TestDrive;

/// <summary>A command queued for the in-client Lua agent.</summary>
internal sealed class ClientCommand
{
    public string Id { get; init; } = string.Empty;
    public string Op { get; init; } = string.Empty;
    public JsonObject Args { get; init; } = new();

    /// <summary>Selector: <c>*</c>, <c>agent:&lt;id&gt;</c>, <c>char:&lt;guid&gt;</c>, <c>name:&lt;name&gt;</c>, <c>ui:&lt;UISet&gt;</c>.</summary>
    public string Target { get; init; } = "*";

    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; init; }
    public DateTime? DeliveredUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public string? AgentId { get; set; }
    public bool? Ok { get; set; }
    public JsonNode? Value { get; set; }
    public string? Error { get; set; }
    public double? ClientDurationMs { get; set; }
    public TaskCompletionSource<ClientCommand> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string State => CompletedUtc != null ? "completed" : DeliveredUtc != null ? "delivered" : "queued";

    public JsonObject ToJson(bool includeArgs = true)
    {
        var o = new JsonObject
        {
            ["id"] = Id,
            ["op"] = Op,
            ["target"] = Target,
            ["state"] = State,
            ["agent"] = AgentId,
            ["success"] = Ok,
            ["error"] = Error,
            ["value"] = Value?.DeepClone(),
            ["created"] = CreatedUtc.ToString("O"),
            ["delivered"] = DeliveredUtc?.ToString("O"),
            ["completed"] = CompletedUtc?.ToString("O"),
            ["client_ms"] = ClientDurationMs,
        };
        if (DeliveredUtc != null && CompletedUtc != null)
        {
            o["roundtrip_ms"] = Math.Round((CompletedUtc.Value - CreatedUtc).TotalMilliseconds, 1);
        }

        if (includeArgs)
        {
            o["args"] = Args.DeepClone();
        }

        return o;
    }
}

/// <summary>One running PINTestDrive Lua agent (one per loaded UI set: LoginUI or MainUI).</summary>
internal sealed class AgentSession
{
    public string AgentId { get; init; } = string.Empty;
    public string UiSet { get; set; } = "?";
    public ulong CharacterGuid { get; set; }
    public string? CharacterName { get; set; }
    public DateTime FirstSeenUtc { get; init; } = DateTime.UtcNow;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public long Syncs { get; set; }
    public JsonObject Info { get; set; } = new();

    /// <summary>Server monotonic ms minus client ms at the last sync (client clock to server clock).</summary>
    public double? ClockOffsetMs { get; set; }

    public JsonObject ToJson() => new()
    {
        ["id"] = AgentId,
        ["uiset"] = UiSet,
        ["char_guid"] = CharacterGuid == 0 ? null : CharacterGuid.ToString(),
        ["char_name"] = CharacterName,
        ["first_seen"] = FirstSeenUtc.ToString("O"),
        ["last_seen"] = LastSeenUtc.ToString("O"),
        ["idle_ms"] = Math.Round((DateTime.UtcNow - LastSeenUtc).TotalMilliseconds),
        ["syncs"] = Syncs,
        ["clock_offset_ms"] = ClockOffsetMs,
        ["info"] = Info.DeepClone(),
    };
}

/// <summary>Agent sessions and the client command queue (thread-safe).</summary>
internal sealed class AgentRegistry
{
    private const ulong GuidMask = 0xffffffffffffff00ul;
    private readonly object _lock = new();
    private readonly Dictionary<string, AgentSession> _agents = new(StringComparer.Ordinal);
    private readonly List<ClientCommand> _queue = [];
    private readonly Dictionary<string, ClientCommand> _byId = new(StringComparer.Ordinal);
    private readonly Queue<string> _completedOrder = new();
    private long _nextId;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TimeSpan AgentStaleAfter { get; set; } = TimeSpan.FromSeconds(10);

    public AgentSession Touch(string agentId, Action<AgentSession> update, out bool isNew)
    {
        lock (_lock)
        {
            isNew = !_agents.TryGetValue(agentId, out var session);
            if (session == null)
            {
                session = new AgentSession { AgentId = agentId };
                _agents[agentId] = session;
            }

            session.LastSeenUtc = DateTime.UtcNow;
            session.Syncs++;
            update(session);
            return session;
        }
    }

    public List<AgentSession> Agents(bool includeStale = false)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            return _agents.Values.Where(a => includeStale || now - a.LastSeenUtc < AgentStaleAfter).OrderByDescending(a => a.LastSeenUtc).ToList();
        }
    }

    /// <summary>
    /// Queues a command. <paramref name="onQueued"/> runs before any agent can take the command (inside the registry
    /// lock), so a timeline entry written there always precedes the delivery entry.
    /// </summary>
    public ClientCommand Enqueue(string target, string op, JsonObject args, TimeSpan timeout, Action<ClientCommand>? onQueued = null)
    {
        ClientCommand cmd;
        TaskCompletionSource signal;
        lock (_lock)
        {
            ExpireLocked();
            cmd = new ClientCommand
            {
                Id = "c" + Interlocked.Increment(ref _nextId),
                Op = op,
                Args = args,
                Target = string.IsNullOrWhiteSpace(target) ? "*" : target.Trim(),
                ExpiresUtc = DateTime.UtcNow + timeout,
            };
            onQueued?.Invoke(cmd); // before the command is visible: if it throws, nothing was queued
            _queue.Add(cmd);
            _byId[cmd.Id] = cmd;
            signal = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signal.TrySetResult();
        _ = ExpireLaterAsync(cmd);
        return cmd;
    }

    /// <summary>Completes the command with a timeout error at its deadline even when nobody polls the registry.</summary>
    private async Task ExpireLaterAsync(ClientCommand cmd)
    {
        var delay = cmd.ExpiresUtc - DateTime.UtcNow + TimeSpan.FromMilliseconds(5);
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay).ConfigureAwait(false);
        }

        lock (_lock)
        {
            ExpireLocked();
        }
    }

    public ClientCommand? Get(string id)
    {
        lock (_lock)
        {
            ExpireLocked();
            return _byId.GetValueOrDefault(id);
        }
    }

    /// <summary>Waits until a command for <paramref name="agent"/> is queued, or the wait elapses; returns what can be delivered.</summary>
    public async Task<List<ClientCommand>> TakeForAgentAsync(AgentSession agent, int max, TimeSpan wait, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + wait;
        while (true)
        {
            Task changed;
            var taken = new List<ClientCommand>();
            lock (_lock)
            {
                ExpireLocked();
                foreach (var cmd in _queue)
                {
                    if (cmd.DeliveredUtc == null && Matches(cmd.Target, agent))
                    {
                        cmd.DeliveredUtc = DateTime.UtcNow;
                        cmd.AgentId = agent.AgentId;
                        taken.Add(cmd);
                        if (taken.Count >= max)
                        {
                            break;
                        }
                    }
                }

                changed = _changed.Task;
            }

            if (taken.Count > 0)
            {
                return taken;
            }

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return taken;
            }

            try
            {
                await changed.WaitAsync(remaining, ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return taken;
            }
        }
    }

    public ClientCommand? Complete(string agentId, string commandId, bool ok, JsonNode? value, string? error, double? clientMs)
    {
        ClientCommand? cmd;
        lock (_lock)
        {
            if (!_byId.TryGetValue(commandId, out cmd) || cmd.CompletedUtc != null)
            {
                return null;
            }

            cmd.AgentId ??= agentId;
            cmd.Ok = ok;
            cmd.Value = value;
            cmd.Error = error;
            cmd.ClientDurationMs = clientMs;
            cmd.CompletedUtc = DateTime.UtcNow;
            _queue.Remove(cmd);
            RememberCompletedLocked(cmd);
        }

        cmd.Done.TrySetResult(cmd);
        return cmd;
    }

    /// <summary>Whether a queued command (selector) would currently reach a live agent.</summary>
    public bool HasLiveAgentFor(string target)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            return _agents.Values.Any(a => now - a.LastSeenUtc < AgentStaleAfter && Matches(target, a));
        }
    }

    public List<ClientCommand> Pending()
    {
        lock (_lock)
        {
            ExpireLocked();
            return _queue.ToList();
        }
    }

    internal static bool Matches(string selector, AgentSession agent)
    {
        if (string.IsNullOrEmpty(selector) || selector == "*")
        {
            return true;
        }

        var colon = selector.IndexOf(':');
        var kind = colon > 0 ? selector[..colon].ToLowerInvariant() : string.Empty;
        var value = colon > 0 ? selector[(colon + 1)..] : selector;
        switch (kind)
        {
            case "agent":
                return string.Equals(agent.AgentId, value, StringComparison.Ordinal);
            case "char":
                return ulong.TryParse(value, out var guid) && agent.CharacterGuid != 0 && (agent.CharacterGuid & GuidMask) == (guid & GuidMask);
            case "name":
                return string.Equals(agent.CharacterName, value, StringComparison.OrdinalIgnoreCase);
            case "ui":
                return string.Equals(agent.UiSet, value, StringComparison.OrdinalIgnoreCase);
            default:
                if (ulong.TryParse(selector, out var bare))
                {
                    return agent.CharacterGuid != 0 && (agent.CharacterGuid & GuidMask) == (bare & GuidMask);
                }

                return string.Equals(agent.AgentId, selector, StringComparison.Ordinal) || string.Equals(agent.CharacterName, selector, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void ExpireLocked()
    {
        var now = DateTime.UtcNow;
        for (var i = _queue.Count - 1; i >= 0; i--)
        {
            var cmd = _queue[i];
            if (cmd.CompletedUtc == null && now > cmd.ExpiresUtc)
            {
                cmd.Ok = false;
                cmd.Error = cmd.DeliveredUtc == null ? "timeout: no agent picked the command up" : "timeout: agent did not report a result";
                cmd.CompletedUtc = now;
                _queue.RemoveAt(i);
                RememberCompletedLocked(cmd);
                cmd.Done.TrySetResult(cmd);
            }
        }
    }

    private void RememberCompletedLocked(ClientCommand cmd)
    {
        _completedOrder.Enqueue(cmd.Id);
        while (_completedOrder.Count > 20_000)
        {
            _byId.Remove(_completedOrder.Dequeue());
        }
    }
}

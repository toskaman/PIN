#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.TestDrive;

public class ScriptGlobals
{
    public object? Hub;
    public object? Shard;
}

/// <summary>Resolved TestDrive options (App.config keys, overridable by environment variables).</summary>
internal sealed record TestDriveOptions(bool Enabled, int Port, string Token, string BindAddress, bool WireTap, int WireDetail)
{
    public static TestDriveOptions From(GameServerSettings settings)
    {
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);

        var enabled = settings.EnableTestDrive;
        if (bool.TryParse(Env("PIN_TESTDRIVE_ENABLE"), out var envEnabled))
        {
            enabled = envEnabled;
        }
        else if (Env("PIN_TESTDRIVE_ENABLE") == "1")
        {
            enabled = true;
        }

        var port = settings.TestDrivePort;
        if (int.TryParse(Env("PIN_TESTDRIVE_PORT"), out var envPort) && envPort > 0)
        {
            port = envPort;
        }

        var token = Env("PIN_TESTDRIVE_TOKEN") ?? settings.TestDriveToken ?? string.Empty;
        var bind = Env("PIN_TESTDRIVE_BIND") ?? settings.TestDriveBindAddress ?? "127.0.0.1";
        var wire = settings.TestDriveWireTap;
        if (bool.TryParse(Env("PIN_TESTDRIVE_WIRETAP"), out var envWire))
        {
            wire = envWire;
        }

        return new TestDriveOptions(enabled, port, token, bind, wire, settings.TestDriveWireDetail);
    }
}

/// <summary>
/// TestDrive hub: lets an external orchestrator drive the real FirefallClient.exe in tandem with this server.
/// <list type="bullet">
/// <item>Client side: the PINTestDrive Lua component syncs with <c>/testdrive/v1/agent/sync</c>; queued client commands
/// are delivered there and the server rings the client with <c>eval pintd_wake</c> (console command → ON_DEBUG_EVAL).</item>
/// <item>Server side: authoritative snapshots, reflective inspection, admin fixtures, EventBus and protocol taps.</item>
/// <item>Both sides are interleaved in one sequenced timeline so scenarios can assert causality and agreement.</item>
/// </list>
/// Development/test only: disabled by default, loopback-only, token protected. Never enable on a public server.
/// </summary>
internal sealed class TestDriveHub : IDisposable
{
    public const string Version = "1.0";
    public const string WakeCommand = "eval pintd_wake";
    private const ulong GuidMask = 0xffffffffffffff00ul;

    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };
    private static TestDriveHub? _instance;

    private readonly ConcurrentDictionary<IShard, ShardState> _shards = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<ulong, DateTime> _lastWake = new();
    private readonly Func<IEnumerable<INetworkPlayer>> _players;
    private readonly ILogger _logger;
    private readonly MiniHttpServer _http;
    private readonly DateTime _startedUtc = DateTime.UtcNow;

    private TestDriveHub(TestDriveOptions options, Func<IEnumerable<INetworkPlayer>> players, ILogger logger)
    {
        Options = options;
        _players = players;
        _logger = logger.ForContext<TestDriveHub>();
        Token = string.IsNullOrEmpty(options.Token) ? Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() : options.Token;
        var address = IPAddress.TryParse(options.BindAddress, out var parsed) ? parsed : IPAddress.Loopback;
        _http = new MiniHttpServer(address, options.Port, HandleAsync, _logger);
    }

    public static TestDriveHub? Instance => _instance;

    public static bool IsRunning => _instance != null;

    public TestDriveOptions Options { get; }

    public string Token { get; }

    public TestDriveTimeline Timeline { get; } = new();

    public AgentRegistry Agents { get; } = new();

    public int Port => _http.Port;

    /// <summary>Starts the hub when enabled by settings or environment. Returns null when disabled.</summary>
    public static TestDriveHub? StartIfEnabled(GameServerSettings settings, Func<IEnumerable<INetworkPlayer>> players, ILogger logger)
    {
        var options = TestDriveOptions.From(settings);
        if (!options.Enabled)
        {
            return null;
        }

        return Start(options, players, logger);
    }

    public static TestDriveHub Start(TestDriveOptions options, Func<IEnumerable<INetworkPlayer>> players, ILogger logger)
    {
        _instance?.Dispose();
        var hub = new TestDriveHub(options, players, logger);
        hub._http.Start();
        _instance = hub;
        TestDriveWire.Configure(options.WireTap, options.WireDetail);
        hub.Timeline.Append("hub", "hub:started", 0, new JsonObject { ["port"] = hub.Port, ["version"] = Version, ["wiretap"] = options.WireTap });
        hub.WriteDiscoveryFile();

        var address = options.BindAddress;
        if (!IPAddress.TryParse(address, out var ip) || !IPAddress.IsLoopback(ip))
        {
            hub._logger.Warning("TestDrive hub is bound to non-loopback address {Address}: anyone who can reach it and knows the token controls this server", address);
        }

        hub._logger.Warning("TestDrive hub ENABLED on http://{Address}:{Port}/testdrive/v1 (token {TokenHint}…). Development/test only — never on a public server", address, hub.Port, hub.Token[..Math.Min(4, hub.Token.Length)]);
        return hub;
    }

    public void Dispose()
    {
        if (ReferenceEquals(_instance, this))
        {
            _instance = null;
        }

        TestDriveWire.Configure(false);
        _http.Dispose();
        foreach (var state in _shards.Values)
        {
            state.Dispose();
        }

        _shards.Clear();
    }

    // ───────────────────────────── Shard thread integration ─────────────────────────────

    /// <summary>Called once per tick from each shard's thread. No-op unless the hub runs.</summary>
    public static void Pump(IShard shard)
    {
        var hub = _instance;
        if (hub == null)
        {
            return;
        }

        try
        {
            hub.PumpShard(shard);
        }
        catch (Exception ex)
        {
            hub._logger.Debug(ex, "TestDrive pump failed");
        }
    }

    private void PumpShard(IShard shard)
    {
        var state = _shards.GetOrAdd(shard, s => new ShardState(s));
        if (!state.Attached)
        {
            state.Attached = true;
            AttachEventBus(shard, state);
            Timeline.Append("server", "server:shard_seen", 0, new JsonObject { ["zone_id"] = shard.ZoneId, ["instance"] = shard.InstanceId.ToString() });
        }

        var budget = 64;
        while (budget-- > 0 && state.Work.TryDequeue(out var work))
        {
            work();
        }

        if (++state.Ticks % 6 == 0)
        {
            ObservePlayers(shard, state);
        }
    }

    /// <summary>Runs on the shard thread. Never executes a timed-out operation off-thread.</summary>
    public async Task<(T Value, bool Synchronized)> RunOnShardAsync<T>(IShard? shard, Func<T> func, TimeSpan timeout)
    {
        if (shard == null || !_shards.TryGetValue(shard, out var state))
        {
            throw new InvalidOperationException("TestDrive shard unavailable; operation was not executed.");
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var claimed = 0;
        state.Work.Enqueue(() =>
        {
            // A timed-out operation that has not started must never execute later.
            if (Interlocked.Exchange(ref claimed, 1) != 0)
            {
                return;
            }

            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        try
        {
            return (await tcs.Task.WaitAsync(timeout).ConfigureAwait(false), true);
        }
        catch (TimeoutException)
        {
            if (Interlocked.Exchange(ref claimed, 1) != 0)
            {
                // It already started on the shard; report uncertainty instead of waiting forever
                // or retrying a mutation. Its side effects may complete on that thread.
                throw new TimeoutException("TestDrive shard operation started but completion is unknown; do not retry a mutation blindly.");
            }

            throw new TimeoutException("TestDrive shard operation expired before execution.");
        }
    }

    private void ObservePlayers(IShard shard, ShardState state)
    {
        foreach (var player in shard.Clients.Values.ToArray())
        {
            var key = player.SocketId;
            var status = player.Status.ToString();
            var guid = player.CharacterId;
            if (!state.LastStatus.TryGetValue(key, out var last) || last.Status != status || last.Character != guid)
            {
                state.LastStatus[key] = (status, guid);
                Timeline.Append("server", "server:player_status", guid, new JsonObject
                {
                    ["socket"] = key,
                    ["status"] = status,
                    ["previous"] = last.Status,
                    ["zone_id"] = shard.ZoneId,
                    ["name"] = player.CharacterEntity != null ? player.CharacterEntity.StaticInfo.DisplayName : null,
                });
            }
        }

        foreach (var gone in state.LastStatus.Keys.Where(k => !shard.Clients.ContainsKey(k)).ToArray())
        {
            if (state.LastStatus.TryRemove(gone, out var was))
            {
                Timeline.Append("server", "server:player_left_shard", was.Character, new JsonObject { ["socket"] = gone, ["zone_id"] = shard.ZoneId });
            }
        }
    }

    private void AttachEventBus(IShard shard, ShardState state)
    {
        var bus = shard.EventBus;
        if (bus == null)
        {
            return;
        }

        var subscribe = typeof(IEventBus).GetMethod(nameof(IEventBus.Subscribe))!;
        var make = typeof(TestDriveHub).GetMethod(nameof(MakeBusHandler), BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var type in DiscoverEventTypes())
        {
            try
            {
                var handler = make.MakeGenericMethod(type).Invoke(this, [shard]);
                if (subscribe.MakeGenericMethod(type).Invoke(bus, [handler]) is IDisposable token)
                {
                    state.Subscriptions.Add(token);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "TestDrive could not subscribe to {Event}", type.Name);
            }
        }
    }

    private Action<T> MakeBusHandler<T>(IShard shard) => evt =>
    {
        try
        {
            ulong character = 0;
            foreach (var p in typeof(T).GetProperties())
            {
                var v = p.GetValue(evt);
                if (v is Entities.Character.CharacterEntity { IsPlayerControlled: true } ce)
                {
                    character = ce.Player?.CharacterId ?? 0;
                    break;
                }

                if (v is INetworkPlayer np)
                {
                    character = np.CharacterId;
                    break;
                }
            }

            var data = StateDumper.Dump(evt, 2, 32) as JsonObject ?? new JsonObject();
            data["zone_id"] = shard.ZoneId;
            Timeline.Append("server", "bus:" + typeof(T).Name, character, data);
        }
        catch
        {
            // Instrumentation must never break gameplay event delivery.
        }
    };

    private static IEnumerable<Type> DiscoverEventTypes()
    {
        Type[] types;
        try
        {
            types = typeof(TestDriveHub).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t != null).ToArray()!;
        }

        return types.Where(t => t.Namespace?.StartsWith("GameServer.Systems", StringComparison.Ordinal) == true
                                && t.Name.EndsWith("Event", StringComparison.Ordinal)
                                && !t.IsAbstract && !t.IsInterface && !t.IsGenericTypeDefinition && !t.IsNested
                                && t.GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>() == null);
    }

    // ───────────────────────────── Players ─────────────────────────────

    public IEnumerable<INetworkPlayer> Players()
    {
        try
        {
            return _players().ToArray();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Selector: <c>*</c> (single/first playing character), decimal guid, <c>name:Foo</c> or a bare name.</summary>
    public INetworkPlayer? FindPlayer(string selector)
    {
        // Round 26: after a client reconnect the previous session lingers (same character) until its timeout; the
        // live session is the playing one connected last.
        var players = Ranked(Players().Where(p => p.CharacterId != 0)).ToList();
        if (string.IsNullOrWhiteSpace(selector) || selector == "*")
        {
            return players.FirstOrDefault();
        }

        if (selector.StartsWith("char:", StringComparison.OrdinalIgnoreCase))
        {
            selector = selector[5..];
        }

        if (ulong.TryParse(selector, NumberStyles.None, CultureInfo.InvariantCulture, out var guid))
        {
            return players.FirstOrDefault(p => (p.CharacterId & GuidMask) == (guid & GuidMask));
        }

        var name = selector.StartsWith("name:", StringComparison.OrdinalIgnoreCase) ? selector[5..] : selector;
        return players.FirstOrDefault(p => p.CharacterEntity != null && string.Equals(p.CharacterEntity.StaticInfo.DisplayName, name, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<INetworkPlayer> Ranked(IEnumerable<INetworkPlayer> players) =>
        players.OrderByDescending(p => p.Status == IPlayer.PlayerStatus.Playing).ThenByDescending(p => p.ConnectedAt);

    private JsonObject DescribePlayer(INetworkPlayer p) => new()
    {
        ["socket"] = p.SocketId,
        ["character_guid"] = p.CharacterId.ToString(),
        ["entity_id"] = (p.CharacterId & GuidMask).ToString(),
        ["name"] = p.CharacterEntity != null ? p.CharacterEntity.StaticInfo.DisplayName : null,
        ["status"] = p.Status.ToString(),
        ["net"] = p.NetClientStatus.ToString(),
        ["zone_id"] = p.AssignedShard?.ZoneId,
        ["shard_instance"] = p.AssignedShard?.InstanceId.ToString(),
        ["endpoint"] = p.RemoteEndpoint?.ToString(),
        ["position"] = p.CharacterEntity != null ? StateDumper.Dump(p.CharacterEntity.Position) : null,
    };

    /// <summary>Rings the in-client agent (throttled) so it syncs immediately instead of at its next poll.</summary>
    public void Wake(INetworkPlayer? player)
    {
        if (player == null || player.CharacterId == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var key = player.CharacterId & GuidMask;
        if (_lastWake.TryGetValue(key, out var last) && now - last < TimeSpan.FromMilliseconds(40))
        {
            return;
        }

        _lastWake[key] = now;
        var shard = player.AssignedShard;
        if (shard != null && _shards.TryGetValue(shard, out var state))
        {
            state.Work.Enqueue(() => player.SendConsoleCommand(WakeCommand));
        }
        else
        {
            player.SendConsoleCommand(WakeCommand);
        }
    }

    private void WakeForTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target == "*")
        {
            foreach (var p in Players().Where(p => p.Status == IPlayer.PlayerStatus.Playing))
            {
                Wake(p);
            }

            return;
        }

        if (target.StartsWith("agent:", StringComparison.Ordinal) || target.StartsWith("ui:", StringComparison.Ordinal))
        {
            var agent = Agents.Agents().FirstOrDefault(a => AgentRegistry.Matches(target, a));
            if (agent?.CharacterGuid is { } g && g != 0)
            {
                Wake(FindPlayer(g.ToString(CultureInfo.InvariantCulture)));
            }

            return;
        }

        Wake(FindPlayer(target));
    }

    // ───────────────────────────── HTTP ─────────────────────────────

    private async Task<MiniHttpResponse> HandleAsync(MiniHttpRequest req, CancellationToken ct)
    {
        const string prefix = "/testdrive/v1";
        var path = req.Path.TrimEnd('/');
        if (path == string.Empty || path == "/" || path == "/testdrive" || path == prefix || path == prefix + "/ping")
        {
            return Ok(new JsonObject { ["service"] = "pin-testdrive", ["version"] = Version });
        }

        if (!path.StartsWith(prefix + "/", StringComparison.Ordinal))
        {
            return Error(404, "unknown path");
        }

        if (!Authorized(req))
        {
            return Error(401, "missing or bad token (header X-TestDrive-Token or ?token=)");
        }

        var seg = path[(prefix.Length + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        JsonObject body;
        try
        {
            body = ParseBody(req);
        }
        catch (Exception ex)
        {
            return Error(400, "invalid body: " + ex.Message);
        }

        try
        {
            switch (seg[0])
            {
                case "status":
                    return Ok(Status());
                case "agents":
                    return Ok(new JsonObject { ["agents"] = new JsonArray(Agents.Agents(Query(req, "stale") == "1").Select(a => (JsonNode)a.ToJson()).ToArray()) });
                case "agent" when seg.Length > 1 && seg[1] == "sync":
                    return await AgentSyncAsync(body, req, ct).ConfigureAwait(false);
                case "players" when seg.Length == 1:
                    return Ok(new JsonObject { ["players"] = new JsonArray(Players().Select(p => (JsonNode)DescribePlayer(p)).ToArray()) });
                case "players" when seg.Length >= 3:
                    return await PlayerRouteAsync(seg[1], seg[2], req, body).ConfigureAwait(false);
                case "client" when seg.Length >= 2 && seg[1] == "commands":
                    return await ClientCommandRouteAsync(seg.Length > 2 ? seg[2] : null, req, body, ct).ConfigureAwait(false);
                case "timeline" when seg.Length == 1:
                    return await TimelineAsync(req, ct).ConfigureAwait(false);
                case "timeline" when seg.Length == 2 && seg[1] == "mark":
                    {
                        var label = body["label"]?.ToString() ?? "mark";
                        var guid = ParseGuid(body["char"]);
                        var entry = Timeline.Append("mark", "mark:" + label, guid, body["data"]?.DeepClone());
                        return Ok(new JsonObject { ["seq"] = entry.Seq, ["t"] = entry.UnixMs, ["mono"] = entry.MonoMs });
                    }

                case "wiretap":
                    if (req.Method == "POST")
                    {
                        TestDriveWire.Configure(
                            body["enabled"]?.GetValue<bool>() ?? TestDriveWire.Enabled,
                            body["detail"] is JsonNode d ? (int)d.GetValue<double>() : null,
                            StringArray(body["exclude"]),
                            StringArray(body["include"]));
                    }

                    return Ok(TestDriveWire.Describe());
                case "catalog":
                    {
                        var offset = int.TryParse(Query(req, "offset"), out var co) ? Math.Max(0, co) : 0;
                        var limit = int.TryParse(Query(req, "limit"), out var cl) ? Math.Clamp(cl, 1, 100_000) : 100_000;
                        return Ok(TestDriveSweep.Catalog(seg.Length > 1 ? seg[1] : null, offset, limit));
                    }

                case "admin" when seg.Length >= 2 && seg[1] == "commands":
                    {
                        var shard = Ranked(Players()).Select(p => p.AssignedShard).FirstOrDefault(s => s != null) ?? _shards.Keys.FirstOrDefault();
                        return Ok(new JsonObject { ["text"] = shard?.Admin?.GetCommandList() });
                    }

                case "server" when seg.Length == 2 && seg[1] == "eval":
                    {
                        var code = body["code"]?.ToString();
                        if (string.IsNullOrWhiteSpace(code)) return Error(400, "body needs 'code'");
                        var shard = Ranked(Players()).Select(p => p.AssignedShard).FirstOrDefault(s => s != null) ?? _shards.Keys.FirstOrDefault();
                        
                        try
                        {
                            var script = Microsoft.CodeAnalysis.CSharp.Scripting.CSharpScript.Create(code, 
                                Microsoft.CodeAnalysis.Scripting.ScriptOptions.Default
                                    .WithReferences(typeof(TestDriveHub).Assembly)
                                    .WithImports("System", "System.Linq", "System.Collections.Generic", "GameServer", "GameServer.Systems", "GameServer.Entities", "GameServer.Systems.TestDrive"), 
                                typeof(ScriptGlobals));
                            script.Compile();
                            var runner = script.CreateDelegate();
                            
                            var (res, sync) = await RunOnShardAsync(shard, () => {
                                return runner(new ScriptGlobals { Hub = this, Shard = shard }).GetAwaiter().GetResult();
                            }, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                            
                            return Ok(new JsonObject { ["result"] = StateDumper.Dump(res), ["synchronized"] = sync });
                        }
                        catch (Exception ex)
                        {
                            return Error(500, ex.Message);
                        }
                    }

                default:
                    return Error(404, "unknown route");
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "TestDrive route {Path} failed", req.Path);
            return Error(500, ex.GetBaseException().Message);
        }
    }

    private JsonObject Status() => new()
    {
        ["service"] = "pin-testdrive",
        ["version"] = Version,
        ["started"] = _startedUtc.ToString("O"),
        ["server_time"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        ["mono"] = Timeline.NowMono,
        ["timeline_seq"] = Timeline.LastSeq,
        ["timeline_first"] = Timeline.FirstAvailableSeq,
        ["port"] = Port,
        ["wiretap"] = TestDriveWire.Describe(),
        ["shards"] = new JsonArray(_shards.Keys.Select(s => (JsonNode)new JsonObject { ["zone_id"] = s.ZoneId, ["instance"] = s.InstanceId.ToString(), ["clients"] = s.Clients.Count }).ToArray()),
        ["players"] = new JsonArray(Players().Select(p => (JsonNode)DescribePlayer(p)).ToArray()),
        ["agents"] = new JsonArray(Agents.Agents().Select(a => (JsonNode)a.ToJson()).ToArray()),
        ["pending_client_commands"] = Agents.Pending().Count,
    };

    private async Task<MiniHttpResponse> PlayerRouteAsync(string selector, string action, MiniHttpRequest req, JsonObject body)
    {
        var player = FindPlayer(selector);
        if (player == null)
        {
            return Error(404, $"no connected character matches '{selector}'");
        }

        var shard = player.AssignedShard;
        var timeout = TimeSpan.FromMilliseconds(1500);
        switch (action)
        {
            case "snapshot":
                {
                    var include = Query(req, "include")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var (snap, sync) = await RunOnShardAsync(shard, () => ServerSnapshot.Build(player, include), timeout).ConfigureAwait(false);
                    snap["synchronized"] = sync;
                    snap["seq"] = Timeline.LastSeq;
                    snap["mono"] = Timeline.NowMono;
                    return Ok(snap);
                }

            case "inspect":
                {
                    var target = Query(req, "root") ?? "player";
                    var path = Query(req, "path");
                    var depth = int.TryParse(Query(req, "depth"), out var dd) ? Math.Clamp(dd, 0, 8) : 3;
                    var max = int.TryParse(Query(req, "max_items"), out var mi) ? Math.Clamp(mi, 1, 5000) : 200;
                    object root = target switch
                    {
                        "character" => (object?)player.CharacterEntity ?? player,
                        "inventory" => (object?)player.Inventory ?? player,
                        "shard" => (object?)shard ?? player,
                        _ => player,
                    };
                    var ((node, err), sync) = await RunOnShardAsync(shard, () =>
                    {
                        var n = StateDumper.DumpPath(root, path, depth, max, out var e);
                        return (n, e);
                    }, timeout).ConfigureAwait(false);
                    if (err != null)
                    {
                        return Error(404, err);
                    }

                    return Ok(new JsonObject { ["root"] = target, ["path"] = path, ["synchronized"] = sync, ["value"] = node });
                }

            case "admin":
                {
                    var commands = StringArray(body["commands"]) ?? (body["command"]?.ToString() is { Length: > 0 } single ? [single] : []);
                    if (commands.Length == 0)
                    {
                        return Error(400, "body needs 'command' or 'commands'");
                    }

                    var results = new JsonArray();
                    foreach (var command in commands)
                    {
                        var entry = Timeline.Append("fixture", "fixture:admin", player.CharacterId, new JsonObject { ["command"] = command });
                        var (error, sync) = await RunOnShardAsync(shard, () =>
                        {
                            try
                            {
                                if (shard?.Admin == null)
                                {
                                    return "shard has no admin service";
                                }

                                return shard.Admin.TryExecuteCommand(command, player) ? null : "unknown admin command";
                            }
                            catch (Exception ex)
                            {
                                return ex.GetBaseException().Message;
                            }
                        }, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                        results.Add(new JsonObject { ["command"] = command, ["ok"] = error == null, ["error"] = error, ["seq"] = entry.Seq, ["synchronized"] = sync });
                    }

                    return Ok(new JsonObject { ["results"] = results });
                }

            case "console":
                {
                    var command = body["command"]?.ToString();
                    if (string.IsNullOrWhiteSpace(command))
                    {
                        return Error(400, "body needs 'command'");
                    }

                    var entry = Timeline.Append("fixture", "fixture:client_console", player.CharacterId, new JsonObject { ["command"] = command });
                    await RunOnShardAsync<bool>(shard, () =>
                    {
                        player.SendConsoleCommand(command);
                        return true;
                    }, timeout).ConfigureAwait(false);
                    return Ok(new JsonObject { ["seq"] = entry.Seq });
                }

            case "nearby":
                {
                    var radius = float.TryParse(Query(req, "radius"), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? Math.Clamp(r, 1f, 5000f) : 100f;
                    var max = int.TryParse(Query(req, "max"), out var mx) ? Math.Clamp(mx, 1, 2000) : 100;
                    var (list, sync) = await RunOnShardAsync(shard, () => TestDriveSweep.Nearby(player, radius, max), timeout).ConfigureAwait(false);
                    list["synchronized"] = sync;
                    return Ok(list);
                }

            case "interact":
                {
                    // The Interact key path of CombatController.ActivateAbility (slot 4, ability 187) run server-side:
                    // the engine refuses scripted input (Player.ActivateTech / BeginInteraction are user-initiated
                    // only), so this is how a test drives a machine and then watches what the real client shows.
                    var target = ulong.TryParse(Query(req, "entity"), out var e) ? e : 0ul;
                    var (answer, sync) = await RunOnShardAsync(shard, () => TestDriveSweep.Interact(player, target), timeout).ConfigureAwait(false);
                    answer["synchronized"] = sync;
                    return Ok(answer);
                }

            case "interactables":
                {
                    var (list, sync) = await RunOnShardAsync(shard, () => TestDriveSweep.Interactables(player), timeout).ConfigureAwait(false);
                    list["synchronized"] = sync;
                    return Ok(list);
                }

            case "sweep":
                {
                    // Exhaustive release sweep: one batch of ids of one kind, executed and undone on the shard thread.
                    var kind = body["kind"]?.ToString() ?? string.Empty;
                    if (Array.IndexOf(TestDriveSweep.Kinds, kind) < 0)
                    {
                        return Error(400, "body needs 'kind': " + string.Join(", ", TestDriveSweep.Kinds));
                    }

                    List<ulong> ids;
                    if (body["ids"] is JsonNode idNode)
                    {
                        ids = AsArray(idNode).Select(ParseGuid).Where(i => i != 0).ToList();
                    }
                    else
                    {
                        var offset = body["offset"] is JsonNode on ? (int)on.GetValue<double>() : 0;
                        var limit = body["limit"] is JsonNode ln ? (int)ln.GetValue<double>() : 25;
                        ids = TestDriveSweep.Ids(kind).Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 500)).ToList();
                    }

                    Timeline.Append("fixture", "fixture:sweep", player.CharacterId, new JsonObject { ["kind"] = kind, ["count"] = ids.Count, ["first"] = ids.FirstOrDefault(), ["last"] = ids.LastOrDefault() });
                    var (batch, sync) = await RunOnShardAsync(shard, () =>
                    {
                        TestDriveSweep.AllowHazards = body["allow_hazards"]?.GetValue<bool>() == true;
                        try
                        {
                            return TestDriveSweep.Run(player, kind, ids, body["keep"]?.GetValue<bool>() == true);
                        }
                        finally
                        {
                            TestDriveSweep.AllowHazards = false;
                        }
                    }, TimeSpan.FromSeconds(120)).ConfigureAwait(false);
                    batch["synchronized"] = sync;
                    return Ok(batch);
                }

            case "wake":
                Wake(player);
                return Ok(new JsonObject());
            default:
                return Error(404, "unknown player action (snapshot, inspect, admin, console, wake)");
        }
    }

    private async Task<MiniHttpResponse> ClientCommandRouteAsync(string? id, MiniHttpRequest req, JsonObject body, CancellationToken ct)
    {
        var waitMs = int.TryParse(Query(req, "wait_ms"), out var w) ? w : body["wait_ms"] is JsonNode wn ? (int)wn.GetValue<double>() : 0;
        waitMs = Math.Clamp(waitMs, 0, 600_000);

        if (req.Method == "GET" && id == null)
        {
            return Ok(new JsonObject { ["pending"] = new JsonArray(Agents.Pending().Select(c => (JsonNode)c.ToJson(false)).ToArray()) });
        }

        ClientCommand? cmd;
        if (id == null)
        {
            if (req.Method != "POST")
            {
                return Error(405, "POST a command");
            }

            var op = body["op"]?.ToString();
            if (string.IsNullOrWhiteSpace(op))
            {
                return Error(400, "body needs 'op'");
            }

            var target = body["target"]?.ToString() ?? "*";
            var args = body["args"] as JsonObject ?? new JsonObject();
            var timeoutMs = body["timeout_ms"] is JsonNode tn ? tn.GetValue<double>() : 30_000;
            var targetGuid = ParseGuid(JsonValue.Create(target.StartsWith("char:", StringComparison.Ordinal) ? target[5..] : target));

            // Written inside the registry lock: a long-polling agent cannot record the delivery before this entry.
            cmd = Agents.Enqueue(target, op!, (JsonObject)args.DeepClone(), TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 100, 3_600_000)), queued =>
                Timeline.Append("hub", "cmd:queued", targetGuid, new JsonObject
                {
                    ["id"] = queued.Id,
                    ["op"] = queued.Op,
                    ["target"] = queued.Target,
                    ["args"] = queued.Args.DeepClone(),
                }));
            WakeForTarget(cmd.Target);
        }
        else
        {
            cmd = Agents.Get(id);
            if (cmd == null)
            {
                return Error(404, "unknown or expired command id");
            }
        }

        if (waitMs > 0 && cmd.CompletedUtc == null)
        {
            try
            {
                await cmd.Done.Task.WaitAsync(TimeSpan.FromMilliseconds(waitMs), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Return the current (incomplete) state.
            }
        }

        return Ok(cmd.ToJson());
    }

    private async Task<MiniHttpResponse> TimelineAsync(MiniHttpRequest req, CancellationToken ct)
    {
        var since = long.TryParse(Query(req, "since"), out var s) ? s : 0;
        var limit = int.TryParse(Query(req, "limit"), out var l) ? Math.Clamp(l, 1, 20_000) : 1000;
        var waitMs = int.TryParse(Query(req, "wait_ms"), out var w) ? Math.Clamp(w, 0, 120_000) : 0;
        var filter = new TimelineFilter(
            Query(req, "src")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Query(req, "kind")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            ParseGuid(JsonValue.Create(Query(req, "char") ?? "0")));
        var (entries, last, truncated) = await Timeline.ReadAsync(since, limit, filter, TimeSpan.FromMilliseconds(waitMs), ct).ConfigureAwait(false);
        return Ok(new JsonObject
        {
            ["entries"] = new JsonArray(entries.Select(e => (JsonNode)e.ToJson()).ToArray()),
            ["next"] = last,
            ["truncated"] = truncated,
            ["first_available"] = Timeline.FirstAvailableSeq,
        });
    }

    // ───────────────────────────── Agent sync ─────────────────────────────

    private async Task<MiniHttpResponse> AgentSyncAsync(JsonObject body, MiniHttpRequest req, CancellationToken ct)
    {
        var info = body["agent"] as JsonObject ?? new JsonObject();
        var agentId = info["id"]?.ToString();
        if (string.IsNullOrWhiteSpace(agentId))
        {
            agentId = Query(req, "agent");
        }

        if (string.IsNullOrWhiteSpace(agentId))
        {
            return Error(400, "agent.id missing");
        }

        var serverMono = Timeline.NowMono;
        var clientNow = info["client_ms"] is JsonNode cm ? TryDouble(cm) : null;
        var session = Agents.Touch(agentId!, a =>
        {
            a.UiSet = info["uiset"]?.ToString() ?? a.UiSet;
            var guid = ParseGuid(info["char_guid"]);
            if (guid != 0)
            {
                a.CharacterGuid = guid;
            }

            a.CharacterName = info["char_name"]?.ToString() ?? a.CharacterName;
            a.Info = (JsonObject)info.DeepClone();
            if (clientNow.HasValue)
            {
                a.ClockOffsetMs = serverMono - clientNow.Value;
            }
        }, out var isNew);

        if (isNew)
        {
            Timeline.Append("hub", "hub:agent_connected", session.CharacterGuid, session.ToJson());
            _logger.Information("TestDrive agent {Agent} connected ({UiSet}, {Name})", session.AgentId, session.UiSet, session.CharacterName);
        }

        var offset = session.ClockOffsetMs;
        foreach (var r in AsArray(body["results"]))
        {
            if (r is not JsonObject ro)
            {
                continue;
            }

            var id = ro["id"]?.ToString();
            if (id == null)
            {
                continue;
            }

            var ok = ro["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var okb) && okb;
            var error = ro["error"]?.ToString();
            var dur = ro["dur"] is JsonNode dn ? TryDouble(dn) : null;
            var cmd = Agents.Complete(session.AgentId, id, ok, ro["value"]?.DeepClone(), error, dur);
            var data = new JsonObject
            {
                ["id"] = id,
                ["op"] = cmd?.Op ?? ro["op"]?.ToString(),
                ["success"] = ok,
                ["error"] = error,
                ["value"] = ro["value"]?.DeepClone(),
                ["client_t"] = ro["t"]?.DeepClone(),
                ["dur_ms"] = dur,
                ["agent"] = session.AgentId,
            };
            AddEstimatedServerTime(data, ro["t"], offset);
            Timeline.Append("client", "result:" + (cmd?.Op ?? ro["op"]?.ToString() ?? "?"), session.CharacterGuid, data);
        }

        foreach (var e in AsArray(body["events"]))
        {
            if (e is not JsonObject eo)
            {
                continue;
            }

            var name = eo["name"]?.ToString() ?? "?";
            var data = new JsonObject
            {
                ["args"] = eo["args"]?.DeepClone(),
                ["client_t"] = eo["t"]?.DeepClone(),
                ["n"] = eo["n"]?.DeepClone(),
                ["agent"] = session.AgentId,
                ["uiset"] = session.UiSet,
            };
            AddEstimatedServerTime(data, eo["t"], offset);
            Timeline.Append("client", "event:" + name, session.CharacterGuid, data);
        }

        foreach (var lg in AsArray(body["logs"]))
        {
            Timeline.Append("client", "log", session.CharacterGuid, new JsonObject { ["text"] = lg?.ToString(), ["agent"] = session.AgentId });
        }

        var waitMs = body["wait_ms"] is JsonNode wn && TryDouble(wn) is { } wd ? Math.Clamp((int)wd, 0, 25_000) : 0;
        var max = body["max"] is JsonNode mn && TryDouble(mn) is { } md ? Math.Clamp((int)md, 1, 200) : 20;
        var commands = await Agents.TakeForAgentAsync(session, max, TimeSpan.FromMilliseconds(waitMs), ct).ConfigureAwait(false);
        foreach (var cmd in commands)
        {
            Timeline.Append("hub", "cmd:delivered", session.CharacterGuid, new JsonObject { ["id"] = cmd.Id, ["op"] = cmd.Op, ["agent"] = session.AgentId });
        }

        return Ok(new JsonObject
        {
            ["server_time"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["mono"] = Timeline.NowMono,
            ["seq"] = Timeline.LastSeq,
            ["commands"] = new JsonArray(commands.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["op"] = c.Op, ["args"] = c.Args.DeepClone() }).ToArray()),
        });
    }

    private static void AddEstimatedServerTime(JsonObject data, JsonNode? clientT, double? offset)
    {
        if (offset.HasValue && clientT != null && TryDouble(clientT) is { } t)
        {
            data["mono_est"] = Math.Round(t + offset.Value, 1);
        }
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private bool Authorized(MiniHttpRequest req)
    {
        var supplied = req.Headers.GetValueOrDefault("X-TestDrive-Token") ?? req.Query.GetValueOrDefault("token") ?? string.Empty;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(Token));
    }

    private static string? Query(MiniHttpRequest req, string key) => req.Query.TryGetValue(key, out var v) ? v : null;

    internal static JsonObject ParseBody(MiniHttpRequest req)
    {
        if (req.Body.Length == 0)
        {
            return new JsonObject();
        }

        var text = req.BodyText.Trim();
        if (text.StartsWith('{'))
        {
            return JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        }

        if (text.StartsWith('['))
        {
            return new JsonObject { ["items"] = JsonNode.Parse(text) };
        }

        // Form encoding fallback (key=value&...; a value that is itself JSON is parsed).
        var o = new JsonObject();
        foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString((eq >= 0 ? pair[..eq] : pair).Replace('+', ' '));
            var value = eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' ')) : string.Empty;
            JsonNode? node;
            try
            {
                node = value.StartsWith('{') || value.StartsWith('[') ? JsonNode.Parse(value) : JsonValue.Create(value);
            }
            catch (JsonException)
            {
                node = JsonValue.Create(value);
            }

            o[key] = node;
        }

        return o;
    }

    /// <summary>Lua tables encode arrays either as JSON arrays or as objects keyed "1","2",...; accept both.</summary>
    internal static IEnumerable<JsonNode?> AsArray(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return [];
            case JsonArray a:
                return a.ToArray();
            case JsonObject o when o.Count > 0 && o.All(kv => int.TryParse(kv.Key, out _)):
                return o.OrderBy(kv => int.Parse(kv.Key, CultureInfo.InvariantCulture)).Select(kv => kv.Value).ToArray();
            case JsonObject o when o.Count == 0:
                return [];
            default:
                return [node];
        }
    }

    private static string[]? StringArray(JsonNode? node)
        => node == null ? null : AsArray(node).Select(n => n?.ToString() ?? string.Empty).Where(s => s.Length > 0).ToArray();

    internal static ulong ParseGuid(JsonNode? node)
    {
        if (node == null)
        {
            return 0;
        }

        if (node is JsonValue v)
        {
            if (v.TryGetValue<ulong>(out var u))
            {
                return u;
            }

            if (v.TryGetValue<long>(out var l) && l > 0)
            {
                return (ulong)l;
            }

            if (v.TryGetValue<int>(out var i) && i > 0)
            {
                return (ulong)i;
            }

            if (v.TryGetValue<uint>(out var ui))
            {
                return ui;
            }

            if (v.TryGetValue<double>(out var d) && d > 0 && d < 1.8e19)
            {
                // Doubles lose the low bits of a 64-bit guid; the low byte is masked everywhere anyway.
                return (ulong)d;
            }

            if (v.TryGetValue<string>(out var s) && ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var su))
            {
                return su;
            }
        }

        return 0;
    }

    private static double? TryDouble(JsonNode node)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d))
            {
                return d;
            }

            if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var ds))
            {
                return ds;
            }
        }

        return null;
    }

    private static MiniHttpResponse Ok(JsonObject o)
    {
        o["ok"] = true;
        return MiniHttpResponse.Json(o.ToJsonString(JsonOut));
    }

    private static MiniHttpResponse Error(int status, string message)
        => MiniHttpResponse.Json(new JsonObject { ["ok"] = false, ["error"] = message }.ToJsonString(JsonOut), status);

    private void WriteDiscoveryFile()
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "pin_testdrive_hub.json");
            File.WriteAllText(path, new JsonObject
            {
                ["url"] = $"http://{(Options.BindAddress == "0.0.0.0" ? "127.0.0.1" : Options.BindAddress)}:{Port}/testdrive/v1",
                ["port"] = Port,
                ["token"] = Token,
                ["pid"] = Environment.ProcessId,
                ["started"] = _startedUtc.ToString("O"),
            }.ToJsonString());
            _logger.Information("TestDrive discovery file: {Path}", path);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "TestDrive discovery file not written");
        }
    }

    private sealed class ShardState : IDisposable
    {
        public ShardState(IShard shard) => Shard = shard;

        public IShard Shard { get; }
        public bool Attached { get; set; }
        public long Ticks { get; set; }
        public ConcurrentQueue<Action> Work { get; } = new();
        public List<IDisposable> Subscriptions { get; } = [];
        public ConcurrentDictionary<uint, (string Status, ulong Character)> LastStatus { get; } = new();

        public void Dispose()
        {
            foreach (var s in Subscriptions)
            {
                try
                {
                    s.Dispose();
                }
                catch
                {
                }
            }

            Subscriptions.Clear();
        }
    }
}

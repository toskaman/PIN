using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameServer;
using GameServer.Systems.SystemEvents;
using GameServer.Systems.TestDrive;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.TestDrive;

/// <summary>
/// TestDrive hub (2026-10-03): the loopback API that lets the orchestrator drive the real client in tandem with
/// the server. These tests exercise it over real HTTP with a simulated in-client agent.
/// </summary>
[Collection("TestDriveHub")]
public sealed class TestDriveHubTests : IDisposable
{
    private const string Token = "unit-test-token";
    private readonly TestDriveHub _hub;
    private readonly HttpClient _http;
    private readonly List<INetworkPlayer> _players = [];

    public TestDriveHubTests()
    {
        var options = new TestDriveOptions(true, 0, Token, "127.0.0.1", WireTap: false, WireDetail: 1);
        _hub = TestDriveHub.Start(options, () => _players, new LoggerConfiguration().CreateLogger());
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_hub.Port}/testdrive/v1/"), Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.Add("X-TestDrive-Token", Token);
    }

    public void Dispose()
    {
        _http.Dispose();
        _hub.Dispose();
    }

    private async Task<JsonObject> GetAsync(string path)
    {
        var text = await _http.GetStringAsync(path);
        return JsonNode.Parse(text)!.AsObject();
    }

    private async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(string path, string json)
    {
        using var resp = await _http.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));
        var text = await resp.Content.ReadAsStringAsync();
        return (resp.StatusCode, JsonNode.Parse(text)!.AsObject());
    }

    [Fact]
    public async Task Ping_IsOpen_ButEverythingElseNeedsTheToken()
    {
        using var anon = new HttpClient { BaseAddress = _http.BaseAddress };
        var ping = await anon.GetAsync("ping");
        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);

        var status = await anon.GetAsync("status");
        Assert.Equal(HttpStatusCode.Unauthorized, status.StatusCode);

        var wrong = await anon.GetAsync("status?token=nope");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var viaQuery = await anon.GetAsync($"status?token={Token}");
        Assert.Equal(HttpStatusCode.OK, viaQuery.StatusCode);
    }

    [Fact]
    public async Task ClientCommand_RoundTripsThroughAgentSync_AndLandsInTimeline()
    {
        // Orchestrator queues a command and waits for the result.
        var post = PostAsync("client/commands", """{"target":"*","op":"call","args":{"fn":"Player.GetInfo"},"timeout_ms":10000,"wait_ms":8000}""");

        // Simulated Lua agent: first sync long-polls and receives the command.
        var (_, first) = await PostAsync("agent/sync", """{"agent":{"id":"A1","uiset":"MainUI","char_guid":"4609535033429053512","char_name":"Tester","client_ms":1000},"wait_ms":5000}""");
        var commands = first["commands"]!.AsArray();
        Assert.Single(commands);
        var id = commands[0]!["id"]!.ToString();
        Assert.Equal("call", commands[0]!["op"]!.ToString());
        Assert.Equal("Player.GetInfo", commands[0]!["args"]!["fn"]!.ToString());

        // Lua encodes arrays as objects keyed "1","2"...: the hub must accept that shape.
        var resultBody = new JsonObject
        {
            ["agent"] = new JsonObject { ["id"] = "A1", ["client_ms"] = 1100 },
            ["results"] = new JsonObject { ["1"] = new JsonObject { ["id"] = id, ["ok"] = true, ["value"] = new JsonObject { ["name"] = "Tester" }, ["t"] = 1090, ["dur"] = 2.5 } },
            ["events"] = new JsonObject { ["1"] = new JsonObject { ["name"] = "ON_PLAYER_READY", ["args"] = new JsonObject(), ["t"] = 1050 } },
        };
        await PostAsync("agent/sync", resultBody.ToJsonString());

        var (status, done) = await post;
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("completed", done["state"]!.ToString());
        Assert.True(done["success"]!.GetValue<bool>());
        Assert.Equal("Tester", done["value"]!["name"]!.ToString());
        Assert.Equal("A1", done["agent"]!.ToString());

        var timeline = await GetAsync("timeline?since=0&limit=100");
        var kinds = timeline["entries"]!.AsArray().Select(e => e!["kind"]!.ToString()).ToList();
        Assert.Contains("hub:agent_connected", kinds);
        Assert.Contains("cmd:queued", kinds);
        Assert.Contains("cmd:delivered", kinds);
        Assert.Contains("result:call", kinds);
        Assert.Contains("event:ON_PLAYER_READY", kinds);
        Assert.True(kinds.IndexOf("cmd:queued") < kinds.IndexOf("cmd:delivered"));
        Assert.True(kinds.IndexOf("cmd:delivered") < kinds.IndexOf("result:call"));

        // Client timestamps are mapped onto the server monotonic clock.
        var evt = timeline["entries"]!.AsArray().First(e => e!["kind"]!.ToString() == "event:ON_PLAYER_READY")!;
        Assert.NotNull(evt["data"]!["mono_est"]);
        Assert.Equal("4609535033429053440", evt["char"]!.ToString());
    }

    [Fact]
    public async Task QueuedEntry_AlwaysPrecedesDelivery_WhenAnAgentIsAlreadyWaiting()
    {
        // Regression (2026-10-03): the hub wrote cmd:queued after releasing the command to a long-polling agent, so
        // cmd:delivered could precede it and break causal ordering checks in the orchestrator.
        for (var i = 0; i < 25; i++)
        {
            var sync = PostAsync("agent/sync", """{"agent":{"id":"RACE","uiset":"MainUI"},"wait_ms":5000}""");
            for (var spin = 0; spin < 200 && !(await GetAsync("agents"))["agents"]!.AsArray().Any(a => a!["id"]!.ToString() == "RACE"); spin++)
            {
                await Task.Delay(5);
            }

            await Task.Delay(i % 5 * 10); // vary how long the agent has been parked in its long-poll
            var (_, queued) = await PostAsync("client/commands", """{"target":"agent:RACE","op":"ping","timeout_ms":5000}""");
            var id = queued["id"]!.ToString();
            var (_, delivered) = await sync;
            Assert.Contains(delivered["commands"]!.AsArray(), c => c!["id"]!.ToString() == id);

            var entries = (await GetAsync("timeline?since=0&limit=20000&kind=cmd:"))["entries"]!.AsArray();
            long Seq(string kind) => entries.Where(e => e!["kind"]!.ToString() == kind && e["data"]!["id"]!.ToString() == id)
                .Select(e => e!["seq"]!.GetValue<long>()).Single();
            Assert.True(Seq("cmd:queued") < Seq("cmd:delivered"), $"iteration {i}: queued after delivered");
        }
    }

    [Fact]
    public async Task Commands_AreRoutedByCharacterSelector_AndIgnoredByOtherAgents()
    {
        var (_, queued) = await PostAsync("client/commands", """{"target":"char:4609535033429053512","op":"snapshot","timeout_ms":5000}""");
        var id = queued["id"]!.ToString();

        var (_, other) = await PostAsync("agent/sync", """{"agent":{"id":"LOGIN","uiset":"LoginUI"},"wait_ms":200}""");
        Assert.Empty(other["commands"]!.AsArray());

        // Low byte differs (client vs server guid encoding): still the same character.
        var (_, mine) = await PostAsync("agent/sync", """{"agent":{"id":"MAIN","uiset":"MainUI","char_guid":"4609535033429053440"},"wait_ms":200}""");
        Assert.Equal(id, mine["commands"]![0]!["id"]!.ToString());
    }

    [Fact]
    public async Task Command_WithoutAgent_TimesOutWithExplicitError()
    {
        var (_, result) = await PostAsync("client/commands", """{"target":"agent:nobody","op":"ping","timeout_ms":200,"wait_ms":3000}""");
        Assert.Equal("completed", result["state"]!.ToString());
        Assert.False(result["success"]!.GetValue<bool>());
        Assert.StartsWith("timeout: no agent", result["error"]!.ToString());
    }

    [Fact]
    public async Task Timeline_LongPollWakesOnNewEntry_AndFilters()
    {
        var since = (await GetAsync("status"))["timeline_seq"]!.GetValue<long>();
        var poll = GetAsync($"timeline?since={since}&kind=mark:&wait_ms=5000");
        await Task.Delay(150);
        await PostAsync("timeline/mark", """{"label":"step-1","data":{"x":1}}""");
        var result = await poll;
        var entries = result["entries"]!.AsArray();
        Assert.Single(entries);
        Assert.Equal("mark:step-1", entries[0]!["kind"]!.ToString());
        Assert.Equal(1, entries[0]!["data"]!["x"]!.GetValue<int>());

        var filtered = await GetAsync($"timeline?since={since}&src=client");
        Assert.Empty(filtered["entries"]!.AsArray());
    }

    [Fact]
    public async Task PlayerRoutes_ReportMissingCharacter()
    {
        using var resp = await _http.GetAsync("players/*/snapshot");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        var players = await GetAsync("players");
        Assert.Empty(players["players"]!.AsArray());
    }

    [Fact]
    public void Pump_TapsShardEventBus_IntoTimeline()
    {
        using var shard = new FakeShard();
        TestDriveHub.Pump(shard); // first pump attaches the EventBus subscriptions
        var since = _hub.Timeline.LastSeq;
        shard.EventBus.Publish(new EntityDamagedEvent(null!, 42, null!));
        var entries = _hub.Timeline.Read(since, 10, new TimelineFilter(KindPrefixes: ["bus:"]), out _, out _);
        var damaged = Assert.Single(entries);
        Assert.Equal("bus:EntityDamagedEvent", damaged.Kind);
        Assert.Equal(42, damaged.Data!["DamageAmount"]!.GetValue<int>());
    }

    [Fact]
    public async Task RunOnShard_ExecutesOnPumpThread_AndCancelsIdleWorkWithoutFallback()
    {
        using var shard = new FakeShard();
        TestDriveHub.Pump(shard);
        var pumper = Task.Run(async () =>
        {
            for (var i = 0; i < 100; i++)
            {
                TestDriveHub.Pump(shard);
                await Task.Delay(10);
            }
        });
        var (_, synced) = await _hub.RunOnShardAsync(shard, () => Environment.CurrentManagedThreadId, TimeSpan.FromSeconds(2));
        Assert.True(synced);
        await pumper;

        var runs = 0;
        await Assert.ThrowsAsync<TimeoutException>(() => _hub.RunOnShardAsync(shard,
            () => Interlocked.Increment(ref runs), TimeSpan.FromMilliseconds(50)));

        // The copy left in the shard queue must not run again when the shard resumes (admin fixtures run once).
        TestDriveHub.Pump(shard);
        TestDriveHub.Pump(shard);
        Assert.Equal(0, Volatile.Read(ref runs));
    }

    [Fact]
    public async Task RunOnShard_UnavailableShardDoesNotExecuteWork()
    {
        var runs = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _hub.RunOnShardAsync<int>(null,
            () => Interlocked.Increment(ref runs), TimeSpan.FromMilliseconds(50)));
        Assert.Equal(0, Volatile.Read(ref runs));
    }

    [Fact]
    public async Task MiniHttp_SupportsKeepAlive_Expect100_AndFormBodies()
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, _hub.Port);
        var stream = tcp.GetStream();
        var form = "label=form-mark&data=%7B%22k%22%3A2%7D";
        var req1 = $"POST /testdrive/v1/timeline/mark?token={Token} HTTP/1.1\r\nHost: localhost\r\nExpect: 100-continue\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: {form.Length}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(req1));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(form));
        var req2 = $"GET /testdrive/v1/status?token={Token} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(req2));

        var buffer = new byte[256 * 1024];
        var text = new StringBuilder();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && CountOccurrences(text.ToString(), "HTTP/1.1 200") < 2)
        {
            var n = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            if (n == 0)
            {
                break;
            }

            text.Append(Encoding.UTF8.GetString(buffer, 0, n));
        }

        var all = text.ToString();
        Assert.Contains("HTTP/1.1 100 Continue", all);
        Assert.Equal(2, CountOccurrences(all, "HTTP/1.1 200"));
        var mark = _hub.Timeline.Read(0, 1000, new TimelineFilter(KindPrefixes: ["mark:form-mark"]), out _, out _);
        Assert.Equal(2, Assert.Single(mark).Data!["k"]!.GetValue<int>());
    }

    private static int CountOccurrences(string text, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }
}

public class TestDriveUnitTests
{
    [Theory]
    [InlineData("*", true)]
    [InlineData("", true)]
    [InlineData("agent:A1", true)]
    [InlineData("agent:A2", false)]
    [InlineData("char:4609535033429053440", true)]
    [InlineData("4609535033429053512", true)]
    [InlineData("char:1234", false)]
    [InlineData("name:tester", true)]
    [InlineData("Tester", true)]
    [InlineData("ui:MainUI", true)]
    [InlineData("ui:LoginUI", false)]
    public void Selector_Matching(string selector, bool expected)
    {
        var agent = new AgentSession { AgentId = "A1", UiSet = "MainUI", CharacterGuid = 4609535033429053512, CharacterName = "Tester" };
        Assert.Equal(expected, AgentRegistry.Matches(selector, agent));
    }

    [Fact]
    public void Timeline_RingOverwritesOldest_AndReportsTruncation()
    {
        var timeline = new TestDriveTimeline(capacity: 16);
        for (var i = 0; i < 40; i++)
        {
            timeline.Append("hub", "k" + i, 0, null);
        }

        var entries = timeline.Read(0, 1000, null, out var last, out var truncated);
        Assert.True(truncated);
        Assert.Equal(16, entries.Count);
        Assert.Equal(40, last);
        Assert.Equal("k39", entries[^1].Kind);
        Assert.Equal(25, timeline.FirstAvailableSeq);
    }

    [Fact]
    public void StateDumper_IsBoundedAndCycleSafe()
    {
        var node = new Node { Name = "a", Position = new Vector3(1, 2, float.NaN) };
        node.Next = node;
        var json = StateDumper.Dump(node, depth: 4)!.AsObject();
        Assert.Equal("a", json["Name"]!.ToString());
        Assert.Equal("<cycle>", json["Next"]!.ToString());
        Assert.Equal("NaN", json["Position"]!["z"]!.ToString());
        Assert.Equal("<threw InvalidOperationException>", json["Broken"]!.ToString());

        var big = StateDumper.Dump(Enumerable.Range(0, 1000).ToList(), depth: 2, maxItems: 10)!.AsArray();
        Assert.Equal(11, big.Count);
        Assert.Equal("…", big[^1]!.ToString());
    }

    [Fact]
    public void ParseGuid_AcceptsStringsAndNumbers()
    {
        Assert.Equal(4609535033429053512ul, TestDriveHub.ParseGuid(JsonValue.Create("4609535033429053512")));
        Assert.Equal(12ul, TestDriveHub.ParseGuid(JsonValue.Create(12)));
        Assert.Equal(0ul, TestDriveHub.ParseGuid(JsonValue.Create("abc")));
        Assert.Equal(0ul, TestDriveHub.ParseGuid(null));
    }

    [Fact]
    public void Options_AreDisabledByDefault()
    {
        Environment.SetEnvironmentVariable("PIN_TESTDRIVE_ENABLE", null);
        var options = TestDriveOptions.From(new GameServerSettings());
        Assert.False(options.Enabled);
        Assert.Equal("127.0.0.1", options.BindAddress);
        Assert.Equal(4499, options.Port);
    }

    private sealed class Node
    {
        public string Name { get; set; } = string.Empty;
        public Vector3 Position { get; set; }
        public Node? Next { get; set; }
        public int Broken => throw new InvalidOperationException();
    }
}

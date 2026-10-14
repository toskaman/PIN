"""Offline tests for the TestDrive orchestrator (Tools/testdrive).

They run the orchestrator against FakeHub (a Python mirror of the GameServer hub) with a simulated
client agent, and against the real Lua agent under lupa. Each failure detector is also shown to fire:
a tandem check that cannot fail proves nothing.

    python -m pytest Tests/TestDrive -q
"""
from __future__ import annotations

import json
import sys
import threading
import time
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(Path(__file__).resolve().parent))

from fakehub import FakeHub, SimAgent  # noqa: E402

from Tools.testdrive import coverage as cov  # noqa: E402
from Tools.testdrive.__main__ import main as cli_main, parse_params  # noqa: E402
from Tools.testdrive.hub import ClientCommandError, Hub, HubError  # noqa: E402
from Tools.testdrive.scenario import REGISTRY, Runner, load_builtin, overall_status, select  # noqa: E402
from Tools.testdrive.scenarios import DEFAULT_EXCLUDED_TAGS  # noqa: E402
from Tools.testdrive.session import distance, mask_guid, number, vec3  # noqa: E402
from Tools.testdrive.timeline import Match, Tail, TimelineTimeout  # noqa: E402

load_builtin()


@pytest.fixture()
def hub_env():
    hub = FakeHub().start()
    agent = SimAgent(hub).start()
    stop = threading.Event()

    def traffic():
        while not stop.is_set():
            hub.world.gameplay_traffic()
            stop.wait(0.4)

    t = threading.Thread(target=traffic, daemon=True)
    t.start()
    client = Hub(hub.url, hub.token, timeout=10)
    deadline = time.time() + 5
    while not client.agents() and time.time() < deadline:
        time.sleep(0.05)
    yield hub, agent, client
    stop.set()
    hub.stop()


def run(client: Hub, tmp_path: Path, patterns=(), tags=(), exclude=DEFAULT_EXCLUDED_TAGS + ("release",), params=None, name="run"):
    # The release pack needs the real game (loadouts, key bindings, encounters); it is exercised in live runs.
    defs = select(patterns, tags, exclude)
    runner = Runner(client, tmp_path / name, params=params or {}, connect_timeout=3, log=lambda _m: None)
    return runner.run(defs)


def statuses(summary):
    return {s["id"]: s["status"] for s in summary["scenarios"]}


# ------------------------------------------------------------------------------------------------ hub client
def test_ping_is_open_but_routes_need_the_token(hub_env):
    hub, _agent, _client = hub_env
    anonymous = Hub(hub.url, "wrong")
    assert anonymous.alive()
    with pytest.raises(HubError) as info:
        anonymous.status()
    assert info.value.status == 401


def test_discover_prefers_environment(monkeypatch, hub_env):
    hub, _agent, _client = hub_env
    monkeypatch.setenv("PIN_TESTDRIVE_URL", f"127.0.0.1:{hub.port}")
    monkeypatch.setenv("PIN_TESTDRIVE_TOKEN", hub.token)
    discovered = Hub.discover()
    assert discovered.url == hub.url
    assert discovered.status()["service"] == "pin-testdrive"


def test_client_command_round_trip_and_failures(hub_env):
    _hub, agent, client = hub_env
    value = client.call_client("ping", {"echo": "x"}, f"agent:{agent.id}", timeout=5)
    assert value["echo"] == "x"
    with pytest.raises(ClientCommandError) as info:
        client.call_client("call", {"fn": "Player.Nope"}, "*", timeout=5)
    assert "unknown member" in info.value.error
    cmd = client.run("ping", {}, "agent:nobody", timeout=0.3)
    assert cmd["success"] is False and cmd["error"].startswith("timeout: no agent")


def test_tail_waits_and_matches(hub_env):
    hub, _agent, client = hub_env
    tail = Tail(client)
    threading.Timer(0.2, lambda: hub.append("server", "bus:EntityDamagedEvent", hub.world.guid, {"Amount": 5})).start()
    e = tail.wait_for(Match(kind="bus:*Damaged*", where={"Amount": lambda a: a == 5}, char=hub.world.client_guid), timeout=3)
    assert e.kind == "bus:EntityDamagedEvent"
    with pytest.raises(TimelineTimeout):
        tail.wait_for(Match(kind="bus:NeverEvent"), timeout=0.3)


def test_value_helpers():
    assert vec3({"x": 1, "y": 2, "z": 3}) == (1.0, 2.0, 3.0)
    assert vec3([{"X": 1, "Y": 2, "Z": 3, "__ud": "u"}]) == (1.0, 2.0, 3.0)
    assert vec3({"1": 1, "2": 2, "3": 3}) == (1.0, 2.0, 3.0)
    assert vec3({"__error": "unavailable"}) is None
    assert distance([0, 0, 0], {"x": 3, "y": 4, "z": 0}) == 5.0
    assert number({"Health": 10, "MaxHealth": 20}, "health") == 10.0
    assert mask_guid("81985529216486706") == mask_guid(81985529216486706 ^ 0x17)
    assert mask_guid("nope") is None


def test_scenario_parameters_override_globals(hub_env, tmp_path):
    _hub, _agent, client = hub_env
    from Tools.testdrive.scenario import scenario

    seen = {}

    @scenario("test.params", "records its parameters", requires="hub")
    def record(td):
        seen.update(td.params)
        td.check(True, "recorded")

    try:
        run(client, tmp_path, patterns=("test.params",), params=parse_params(["tolerance=3", "test.params.tolerance=1.5"]))
        assert seen["tolerance"] == 1.5
        with pytest.raises(SystemExit):
            parse_params(["test.params=5"])
    finally:
        REGISTRY.pop("test.params", None)


def test_parse_params_routes_scenario_keys():
    params = parse_params(["tolerance=3", "tandem.inventory_grant.item=86154", "tandem.position.tolerance=1.5"])
    assert params["tolerance"] == 3
    assert params["tandem.inventory_grant"] == {"item": 86154}
    assert params["tandem.position"] == {"tolerance": 1.5}


# ------------------------------------------------------------------------------------------------ scenarios
def test_default_run_passes_against_a_consistent_world(hub_env, tmp_path):
    _hub, _agent, client = hub_env
    summary = run(client, tmp_path)
    result = statuses(summary)
    assert result.pop("tandem.inventory_grant") == "SKIP"
    assert set(result.values()) == {"PASS"}, json.dumps([s for s in summary["scenarios"] if s["status"] != "PASS"], indent=1)
    assert summary["status"] == "PASS"
    out = tmp_path / "run"
    for name in ("run.json", "report.md", "junit.xml", "timeline.jsonl"):
        assert (out / name).is_file(), name
    teleport = json.loads((out / "scenarios" / "tandem.teleport.json").read_text())
    slice_lines = (out / teleport["timeline_file"]).read_text().splitlines()
    kinds = [json.loads(line)["kind"] for line in slice_lines]
    assert kinds[0] == "mark:scenario:tandem.teleport:start" and kinds[-1] == "mark:scenario:tandem.teleport:end"
    assert "fixture:admin" in kinds and "s2c:ForcedMovement" in kinds
    assert "PASS" in (out / "report.md").read_text()


def test_opt_in_scenarios_and_parameters(hub_env, tmp_path):
    _hub, _agent, client = hub_env
    summary = run(client, tmp_path, patterns=("tandem.death_respawn", "agent.reload_ui", "tandem.inventory_grant"),
                  exclude=(), params={"tandem.inventory_grant": {"item": 30298}})
    assert statuses(summary) == {"agent.reload_ui": "PASS", "tandem.death_respawn": "PASS", "tandem.inventory_grant": "PASS"}


def test_default_selection_excludes_destructive_and_slow():
    ids = {d.id for d in select((), (), DEFAULT_EXCLUDED_TAGS)}
    assert "tandem.death_respawn" not in ids and "agent.reload_ui" not in ids
    assert {"tandem.position", "tandem.teleport", "protocol.unhandled"} <= ids
    assert "tandem.death_respawn" in {d.id for d in select(("tandem.death_respawn",), (), DEFAULT_EXCLUDED_TAGS)}


@pytest.mark.parametrize("inject, scenario_id, needle", [
    (lambda w: setattr(w, "client_position_offset", [9.0, 0.0, 0.0]), "tandem.position", "positions agree"),
    (lambda w: setattr(w, "drop_client_position_updates", True), "tandem.teleport", "client position reached"),
    (lambda w: setattr(w, "health_event_before_server", True), "tandem.damage_heal", "fixture -> server damage event"),
    (lambda w: setattr(w, "unhandled", ["BaseController.Unimplemented"]), "protocol.unhandled", "no unhandled"),
    (lambda w: setattr(w, "client_missions", [77]), "tandem.missions", "active mission"),
    (lambda w: setattr(w, "client_zone", 1030), "tandem.identity", "zone id"),
])
def test_each_detector_fires(hub_env, tmp_path, inject, scenario_id, needle):
    hub, _agent, client = hub_env
    inject(hub.world)
    time.sleep(0.5)  # let traffic/agent info pick up the change
    summary = run(client, tmp_path, patterns=(scenario_id,), exclude=())
    (only,) = summary["scenarios"]
    assert only["status"] == "FAIL", only
    assert any(needle in c["name"] and not c["ok"] for c in only["checks"]) or needle in only["reason"], only


def test_unpaired_character_blocks_with_an_explanation(hub_env, tmp_path):
    hub, _agent, client = hub_env
    hub.world.client_guid += 0x1000  # the client is someone else: never compare two different characters
    time.sleep(0.5)
    summary = run(client, tmp_path, patterns=("tandem.identity",))
    (only,) = summary["scenarios"]
    assert only["status"] == "BLOCKED" and "no in-world client agent paired" in only["reason"], only


def test_missing_agent_blocks_instead_of_hanging(tmp_path):
    with FakeHub() as hub:
        client = Hub(hub.url, hub.token, timeout=5)
        t0 = time.monotonic()
        summary = run(client, tmp_path, patterns=("agent.handshake", "tandem.position", "hub.status"))
        assert time.monotonic() - t0 < 20
        assert statuses(summary) == {"agent.handshake": "BLOCKED", "tandem.position": "BLOCKED", "hub.status": "PASS"}
        assert overall_status(summary["scenarios"]) == "PARTIAL"


def test_broken_scenario_is_an_error_not_a_crash(hub_env, tmp_path):
    _hub, _agent, client = hub_env
    from Tools.testdrive.scenario import scenario

    @scenario("test.broken", "raises", requires="hub")
    def broken(td):
        raise KeyError("boom")

    @scenario("test.empty", "records nothing", requires="hub")
    def empty(td):
        pass

    try:
        summary = run(client, tmp_path, patterns=("test.*",))
        assert statuses(summary) == {"test.broken": "ERROR", "test.empty": "FAIL"}
        junit = (tmp_path / "run" / "junit.xml").read_text()
        assert 'errors="1"' in junit and 'failures="1"' in junit
    finally:
        REGISTRY.pop("test.broken", None)
        REGISTRY.pop("test.empty", None)


# ------------------------------------------------------------------------------------------------ coverage
def test_coverage_from_a_run(hub_env, tmp_path):
    hub, _agent, client = hub_env
    hub.world.unhandled = ["BaseController.Unimplemented"]
    run(client, tmp_path)
    data = cov.build([tmp_path / "run"], ROOT)
    cats = data["categories"]
    assert {"ping", "call", "snapshot", "chat", "info"} <= set(cats["client.ops"]["observed"])
    assert cats["client.ops"]["universe_size"] >= 15 and 0 < cats["client.ops"]["percent"] < 100
    assert {"tp", "hurtme", "healme"} <= set(cats["server.admin"]["observed"])
    assert "Player.GetPosition" in cats["client.api"]["observed"]
    assert "ON_HEALTH_CHANGED" in cats["client.events"]["observed"]
    assert "EntityDamagedEvent" in cats["server.bus"]["observed"]
    assert "BaseController.MovementInput" in cats["server.handlers"]["observed"]
    assert "BaseController.Unimplemented" in cats["server.unhandled"]["observed"]
    assert "movement" in cats["features"]["observed"]
    assert "tandem.teleport" in cats["server.admin"]["scenarios"]["tp"]
    md = cov.render(data)
    assert "| Agent operations (`client.ops`) |" in md and "Not covered" in md
    assert cov.check_thresholds(data, {"client.ops": 100}) and not cov.check_thresholds(data, {"client.ops": 1})


def test_universes_follow_the_sources():
    assert {"ping", "call", "calls", "snapshot", "wait_event"} <= cov.universe_client_ops(ROOT)
    assert "position" in cov.universe_snapshot_sections(ROOT)
    assert {"ON_HEALTH_CHANGED", "ON_DEATH"} <= cov.universe_client_events(ROOT)
    assert {"EntityDamagedEvent", "CharacterDiedEvent"} <= cov.universe_server_bus(ROOT)
    assert "Character.BaseController.PlayerReady" in cov.universe_server_handlers(ROOT)
    admin, aliases = cov.universe_admin(ROOT)
    assert {"tp", "hurtme", "mission", "zone"} <= admin and aliases["teleport"] == "tp"


# ------------------------------------------------------------------------------------------------ CLI
def test_cli_run_and_coverage(hub_env, tmp_path, capsys):
    hub, _agent, _client = hub_env
    out = tmp_path / "cli"
    code = cli_main(["--url", hub.url, "--token", hub.token, "run", "hub.status", "tandem.position",
                     "--out", str(out), "--coverage", "--world-timeout", "5"])
    assert code == 0, capsys.readouterr()
    assert (out / "coverage.md").is_file()
    code = cli_main(["coverage", str(tmp_path), "--out", str(tmp_path / "all.md"), "--min", "client.ops=1"])
    assert code == 0 and (tmp_path / "all.json").is_file()
    assert cli_main(["--url", hub.url, "--token", "bad", "status"]) == 3
    assert cli_main(["list"]) == 0
    assert "tandem.teleport" in capsys.readouterr().out


def test_cli_run_without_hub_explains(tmp_path, capsys):
    code = cli_main(["--url", "http://127.0.0.1:9", "--token", "x", "run", "hub.status", "--out", str(tmp_path / "x")])
    assert code == 3
    assert "PIN_TESTDRIVE_ENABLE" in capsys.readouterr().err


# ------------------------------------------------------------------------------------------------ real Lua agent
lupa = pytest.importorskip("lupa")


def test_real_lua_agent_end_to_end(tmp_path):
    from luaagent import LuaAgentHost

    with FakeHub() as hub:
        host = LuaAgentHost(f"http://127.0.0.1:{hub.port}", hub.token,
                            {"char_guid": str(hub.world.client_guid)}).start()
        try:
            client = Hub(hub.url, hub.token, timeout=10)
            deadline = time.time() + 10
            while not client.agents() and time.time() < deadline:
                time.sleep(0.05)
            (agent,) = client.agents()
            assert agent["uiset"] == "MainUI" and agent["id"].endswith("-MainUI")
            target = f"agent:{agent['id']}"
            assert client.call_client("call", {"fn": "Player.GetPosition"}, target, 5)[0]["x"] == 100.0
            t0 = time.monotonic()
            assert client.call_client("ping", {"echo": 7}, target, 5)["echo"] == 7
            assert time.monotonic() - t0 < 3

            # events forwarded by the agent land in the timeline; wait_event resolves on them
            waiter = client.enqueue("wait_event", {"name": "ON_SPAWN", "timeout_s": 5}, target, timeout_ms=8000)
            time.sleep(0.3)
            host.inject_event("on_spawn", {"reason": "test"})  # the engine sends lower-case names
            done = client.command(waiter["id"], wait_ms=5000)
            assert done["success"] and done["value"]["event"] == "ON_SPAWN"
            tail = Tail(client, since=0)
            tail.wait_for(Match(kind="event:ON_SPAWN", src="client"), timeout=5)

            # acting like the HUD: ability slot, item, interaction, userdata ids compared with isequal
            assert client.call_client("activate", {"slot": 1}, target, 5)["activated"] == 5001
            assert client.call_client("activate", {"item": 77}, target, 5)["activated"] == 77
            assert client.call_client("activate", {"slot": 4}, target, 5)["activated"] == 5004
            assert client.call_client("equip_loadout", {"loadout": 25772}, target, 5)["name"] == "Loadout 25772"
            bad = client.run("equip_loadout", {"loadout": 1}, target, timeout=5)
            assert not bad["success"] and "no loadout 1" in bad["error"]
            done = client.run("activate", {"slot": 9}, target, timeout=5)
            assert not done["success"] and "no ability in slot 9" in done["error"]
            inter = client.call_client("interact", {"entity": "123"}, target, 5)
            assert inter["api"] == "Player.BeginInteraction" and inter["interacted"] == "123"
            assert client.call_client("end_interaction", {}, target, 5) is True
            eq = client.call_client("equals", {"fn": "Player.GetCurrentLoadoutId", "expected": [111, 25772]}, target, 5)
            assert eq["match"] == 25772
            members = client.call_client("api", {"ns": "Player"}, target, 5)["members"]
            assert "ActivateTech:function" in members

            # the agent-only scenarios pass against the real Lua implementation
            summary = run(client, tmp_path, patterns=("agent.handshake", "agent.async", "agent.errors", "agent.eval"))
            assert set(statuses(summary).values()) == {"PASS"}, json.dumps(summary["scenarios"], indent=1)[:4000]
        finally:
            host.stop()


# ------------------------------------------------------------------------------------------------ MCP server
def test_mcp_server_drives_client_and_server(hub_env, monkeypatch):
    import io
    from Tools.testdrive import mcp_server

    hub, _agent, _client = hub_env
    monkeypatch.setenv("PIN_TESTDRIVE_URL", hub.url)
    monkeypatch.setenv("PIN_TESTDRIVE_TOKEN", hub.token)
    monkeypatch.setattr(mcp_server, "_hub", None)
    requests = [
        {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2024-11-05"}},
        {"jsonrpc": "2.0", "method": "notifications/initialized"},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/list"},
        {"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {"name": "client_call", "arguments": {"fn": "Player.GetPosition"}}},
        {"jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": {"name": "admin", "arguments": {"commands": ["tp 1 2 3"]}}},
        {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "snapshot", "arguments": {"include": ["missions"]}}},
        {"jsonrpc": "2.0", "id": 6, "method": "tools/call", "params": {"name": "timeline", "arguments": {"kind": "fixture:"}}},
        {"jsonrpc": "2.0", "id": 7, "method": "tools/call", "params": {"name": "nope", "arguments": {}}},
    ]
    monkeypatch.setattr("sys.stdin", io.StringIO("\n".join(json.dumps(r) for r in requests) + "\n"))
    out = io.StringIO()
    monkeypatch.setattr("sys.stdout", out)
    mcp_server.main([])
    replies = {r["id"]: r for r in map(json.loads, out.getvalue().splitlines())}
    assert replies[1]["result"]["serverInfo"]["name"] == "pin-testdrive"
    assert {"client_call", "admin", "timeline", "sweep", "watch", "press", "logs"} <= {t["name"] for t in replies[2]["result"]["tools"]}
    assert '"x": 100.0' in replies[3]["result"]["content"][0]["text"]
    assert '"ok": true' in replies[4]["result"]["content"][0]["text"]
    assert '"server"' in replies[5]["result"]["content"][0]["text"]
    assert "tp 1 2 3" in replies[6]["result"]["content"][0]["text"]
    assert replies[7]["error"]["code"] == -32602


def test_mcp_server_over_http(hub_env, monkeypatch):
    import threading as _t
    import urllib.request as _u
    from Tools.testdrive import mcp_server

    hub, _agent, _client = hub_env
    monkeypatch.setenv("PIN_TESTDRIVE_URL", hub.url)
    monkeypatch.setenv("PIN_TESTDRIVE_TOKEN", hub.token)
    monkeypatch.setattr(mcp_server, "_hub", None)
    server = mcp_server.make_http_server("127.0.0.1", 0, "s3cret")
    _t.Thread(target=server.serve_forever, daemon=True).start()
    base = f"http://127.0.0.1:{server.server_address[1]}"
    try:
        def post(path, body):
            req = _u.Request(base + path, data=json.dumps(body).encode(), method="POST", headers={"Content-Type": "application/json"})
            with _u.urlopen(req, timeout=20) as r:
                return json.loads(r.read() or b"null")
        init = post("/s3cret/mcp", {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {}})
        assert init["result"]["serverInfo"]["name"] == "pin-testdrive"
        call = post("/s3cret/mcp", {"jsonrpc": "2.0", "id": 2, "method": "tools/call",
                                    "params": {"name": "client_call", "arguments": {"fn": "Player.GetPosition"}}})
        assert '"x": 100.0' in call["result"]["content"][0]["text"]
        with pytest.raises(Exception):
            post("/wrong/mcp", {"jsonrpc": "2.0", "id": 3, "method": "tools/list"})
    finally:
        server.shutdown()

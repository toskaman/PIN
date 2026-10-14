"""PIN TestDrive MCP server: lets an AI assistant drive and debug the real client and the server live.

Register it in an MCP client (stdio), for example from the PIN repository:
    claude mcp add pin-testdrive -- python -m Tools.testdrive.mcp_server
or in any MCP client config: command "python", args ["-m", "Tools.testdrive.mcp_server"], cwd = the PIN folder.
It talks to the running GameServer's TestDrive hub (PIN_TESTDRIVE_URL/TOKEN or the hub discovery file) and can read
the server and client logs. Development/test only, like the hub itself. Standard library only.
"""
from __future__ import annotations

import json
import os
import re
import sys
import time
import math
import contextvars
import threading
from pathlib import Path
from typing import Any, Callable

from .hub import ClientCommandError, Hub, HubError
from .launcher import LaunchError, default_root
from .session import ScenarioBlocked

ROOT = default_root()
PROTOCOL = "2024-11-05"
CLIENT_LOG = Path(os.environ.get("LOCALAPPDATA", str(Path.home()))) / "Red 5 Studios" / "Firefall" / "console.log"

_hub: Hub | None = None
_cursor = 0
_hub_scope = contextvars.ContextVar("qa_hub", default="default")
_endpoints: dict[str, Hub] = {}
_timeline_cursors: dict[tuple, int] = {}
_qa_lock = threading.RLock()


def resolve_hub(name: str = "default") -> Hub:
    if name != "default":
        with _qa_lock:
            if name not in _endpoints:
                raise ValueError("unknown hub; register its explicit endpoint first")
            return _endpoints[name]
    token = _hub_scope.set("default")
    try:
        return hub()
    finally:
        _hub_scope.reset(token)


def hub() -> Hub:
    global _hub
    if _hub_scope.get() != "default":
        return resolve_hub(_hub_scope.get())
    if _stack is not None:
        return _stack.hub
    fresh = Hub.discover()
    # A restarted GameServer writes a new token to the discovery file: follow it instead of keeping a stale one.
    if _hub is None or not _hub.token or (fresh.token and fresh.token != _hub.token) or fresh.url != _hub.url:
        _hub = fresh
    return _hub


# ------------------------------------------------------------------ stack control (launch from the MCP)
_stack = None
_release_proc = None


def t_stack_start(a: dict) -> Any:
    """Starts WebHostManager, MatrixServer, GameServer (TestDrive on) and, unless client=false, the real client."""
    global _stack
    from .launcher import Stack
    from .session import wait_world_session
    if _stack is not None and any(p.poll() is None for _n, p in _stack.processes):
        return {"already_running": [(n, p.pid) for n, p in _stack.processes if p.poll() is None]}
    out = ROOT / "Tools" / "testdrive" / "runs" / ("live_" + time.strftime("%Y%m%dT%H%M%S"))
    stack = Stack(ROOT, config=a.get("config", "auto"), wiretap=bool(a.get("wiretap", True)),
                  artifacts=out / "processes", log=lambda _m: None)
    try:
        stack.start_servers(float(a.get("server_timeout", 180)))
        result: dict[str, Any] = {"servers": [(n, p.pid) for n, p in stack.processes], "logs": str(out / "processes")}
        if a.get("client", True):
            stack.start_client()
            if a.get("wait_world", True):
                target, _player, guid, name = wait_world_session(stack.hub, float(a.get("world_timeout", 300)))
                result["in_world"] = {"target": target, "character": name, "guid": guid}
    except (LaunchError, ScenarioBlocked, HubError, OSError):
        # Stop only this attempt's children; a pre-existing external hub remains untouched.
        stack.stop()
        _stack = None
        raise
    _stack = stack
    return result


def t_stack_stop(a: dict) -> Any:
    global _stack
    if _stack is None:
        return "no stack started from the MCP"
    _stack.stop()
    _stack = None
    return "stopped"


def t_stack_status(a: dict) -> Any:
    out: dict[str, Any] = {"release_run": None}
    if _stack is not None:
        out["processes"] = {n: {"pid": p.pid, "exit": p.poll()} for n, p in _stack.processes}
        out["client_failure"] = _stack.client_failure()
        out["client_memory_mb"] = _stack.client_memory_mb()
    if _release_proc is not None:
        out["release_run"] = {"pid": _release_proc.pid, "exit": _release_proc.poll()}
    return out


def t_client_restart(a: dict) -> Any:
    from .session import wait_world_session
    if _stack is None:
        return "no stack started from the MCP (use stack_start)"
    previous_agents = {agent.get("id") for agent in _stack.hub.agents()}
    _stack.restart_client()
    deadline = time.monotonic() + float(a.get("world_timeout", 300))
    # The previous agent and Playing character remain visible briefly after the
    # process exits. Require the replacement agent before reporting readiness.
    while True:
        replacements = [agent for agent in _stack.hub.agents()
                        if agent.get("id") not in previous_agents
                        and (agent.get("uiset") or "").lower() == "mainui"]
        if replacements:
            break
        if time.monotonic() >= deadline:
            raise ScenarioBlocked("replacement MainUI agent did not connect after client restart")
        time.sleep(0.5)
    target, _player, guid, name = wait_world_session(
        _stack.hub, max(0, deadline - time.monotonic()), f"agent:{replacements[0]['id']}")
    return {"in_world": {"target": target, "character": name, "guid": guid}}


def t_client_add(a: dict) -> Any:
    """A further real client on its own test account/character, for multiplayer QA."""
    from .accounts import ensure_character
    from .session import wait_world_session
    if _stack is None:
        return "no stack started from the MCP (use stack_start)"
    label = a.get("label", "b")
    account = a.get("account", f"testdrive-{label}@pin.local")
    password = a.get("password", "testdrive")
    character = a.get("character", f"Wingman{label.capitalize()}")
    char = ensure_character(account, password, character, int(a.get("frame", 76331)))
    process = _stack.start_extra_client(label, account, password, character)
    result: dict[str, Any] = {"process": process.pid, "account": account, "character": char}
    if a.get("wait_world", True):
        target, _player, guid, name = wait_world_session(_stack.hub, float(a.get("world_timeout", 300)),
                                                         player=character)
        result["in_world"] = {"target": target, "character": name, "guid": guid}
        if name != character:
            raise ScenarioBlocked(f"client {label} entered the world as {name!r}, expected {character!r}")
    return result


def t_processes(a: dict) -> Any:
    """Memory (private MB / working set MB) and CPU time of the PIN processes, wherever they were started."""
    import subprocess
    ps = ("Get-Process FirefallClient,GameServer,MatrixServer,WebHostManager -ErrorAction SilentlyContinue | "
          "Select-Object Name,Id,@{n='private_mb';e={[math]::Round($_.PrivateMemorySize64/1MB)}},"
          "@{n='working_set_mb';e={[math]::Round($_.WorkingSet64/1MB)}},@{n='cpu_s';e={[math]::Round($_.CPU)}},"
          "@{n='threads';e={$_.Threads.Count}},StartTime | ConvertTo-Json")
    r = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True, timeout=60)
    try:
        value = json.loads(r.stdout or "[]")
    except ValueError:
        return r.stdout or r.stderr
    return value if isinstance(value, list) else [value]


def t_kill_all(a: dict) -> Any:
    """Stops only processes owned by this MCP; external sessions remain intact."""
    import subprocess
    global _stack, _release_proc
    out = []
    if _release_proc is not None and _release_proc.poll() is None:
        out.append(subprocess.run(["taskkill", "/F", "/T", "/PID", str(_release_proc.pid)], capture_output=True, text=True).stdout.strip())
    _release_proc = None
    if _stack is not None:
        try:
            _stack.stop(5)
        except Exception as exc:  # noqa: BLE001
            out.append(f"stack stop: {exc}")
        _stack = None
    out.append("only owned processes stopped; external clients and servers were not targeted")
    return out


def t_release_run(a: dict) -> Any:
    """Runs the whole release pipeline (_scratch/claude_stage/release_run.ps1: build, unit tests, preflight, every
    live scenario with crash recovery) in its own console window; follow it with timeline/logs/stack_status."""
    global _release_proc
    import subprocess
    if _release_proc is not None and _release_proc.poll() is None:
        return {"already_running": _release_proc.pid}
    if _stack is not None:
        t_stack_stop({})
    script = ROOT / "_scratch" / "claude_stage" / "release_run.ps1"
    if not script.is_file():
        return f"missing {script}"
    flags = getattr(subprocess, "CREATE_NEW_CONSOLE", 0)
    _release_proc = subprocess.Popen(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(script)],
                                     cwd=str(ROOT), creationflags=flags)
    return {"started": _release_proc.pid, "log": str(ROOT / "_scratch" / "claude_stage" / "release_run.log"),
            "report": str(ROOT / "Tools" / "testdrive" / "runs" / "release" / "report.md")}


def _tail(path: Path, lines: int, grep: str | None) -> str:
    if not path.is_file():
        return f"(no file {path})"
    with path.open("rb") as handle:
        handle.seek(0, 2)
        size = handle.tell()
        handle.seek(max(0, size - 2_000_000))
        text = handle.read().decode("utf-8", errors="replace").splitlines()
    if grep:
        text = [l for l in text if grep.lower() in l.lower()]
    result = "\n".join(text[-max(1, min(lines, 10000)):])
    return re.sub(r"(?i)(--testdrive_token=|[?&](?:token|password)=|X-TestDrive-Token\s*[:=]\s*)([^\s&\"']+)",
                  r"\1[REDACTED]", result)


def _latest(pattern: str) -> Path | None:
    # Serilog paths are relative to the launched executable's working directory.
    # TestDrive launches from its build output; root/logs alone can therefore be stale.
    project = "MatrixServer" if pattern.startswith("matrix_") else "GameServer"
    folders = [ROOT / "logs"]
    for config in ("Release", "Debug"):
        folders.extend((ROOT / "UdpHosts" / project / "bin" / config).glob("net*/logs"))
    files = [path for folder in folders for path in folder.glob(pattern) if path.is_file()]
    return max(files, key=lambda p: p.stat().st_mtime_ns) if files else None


# --------------------------------------------------------------------------------------------- tools
def t_status(_: dict) -> Any:
    return hub().status()


def t_client_call(a: dict) -> Any:
    return hub().call_client("call", {"fn": a["fn"], "args": a.get("args") or []}, a.get("target", "*"), float(a.get("timeout", 30)))


def t_client_op(a: dict) -> Any:
    return hub().call_client(a["op"], a.get("args") or {}, a.get("target", "*"), float(a.get("timeout", 30)))


def t_client_eval(a: dict) -> Any:
    return hub().call_client("eval", {"code": a["code"]}, a.get("target", "*"), float(a.get("timeout", 30)))


def t_server_eval(a: dict) -> Any:
    return hub().server_eval(a["code"])


def t_snapshot(a: dict) -> Any:
    out = {"server": hub().snapshot(a.get("player", "*"), a.get("include"))}
    if a.get("client", True):
        try:
            out["client"] = hub().call_client("snapshot", {"sections": a["sections"]} if a.get("sections") else {},
                                              a.get("target", "*"), 30)
        except ClientCommandError as exc:
            out["client_error"] = exc.error
    return out


def t_inspect(a: dict) -> Any:
    return hub().inspect(a.get("player", "*"), a.get("root", "player"), a.get("path"), int(a.get("depth", 3)), int(a.get("max_items", 200)))


def t_admin(a: dict) -> Any:
    commands = a["commands"] if isinstance(a.get("commands"), list) else [a["commands"]]
    return hub().admin(a.get("player", "*"), *commands)


def t_timeline(a: dict) -> Any:
    """Reads the unified timeline. Without 'since' it continues where the previous call stopped."""
    endpoint = hub()
    key = (endpoint.url, endpoint.token, a.get("cursor_id", "default"), a.get("src"), a.get("kind"))
    with _qa_lock:
        since = int(a["since"]) if a.get("since") is not None else _timeline_cursors.get(key, 0)
    page = endpoint.timeline(since=since, limit=int(a.get("limit", 200)), src=a.get("src"), kind=a.get("kind"),
                          wait_ms=int(a.get("wait_ms", 0)))
    from .timeline_delivery import bound_page
    page = bound_page(page)
    with _qa_lock:
        if len(_timeline_cursors) > 256:
            _timeline_cursors.clear()
        _timeline_cursors[key] = int(page.get("next", since))
    return page


def t_timeline_export(a: dict) -> Any:
    from .timeline_delivery import export_range
    directory = ROOT / "Tools" / "testdrive" / "runs" / "timeline_exports"
    if not directory.resolve().is_relative_to(ROOT.resolve()):
        raise ValueError("timeline export directory escapes the workspace")
    return export_range(hub(), directory, since=a["since"], until=a["until"],
                        max_pages=a.get("max_pages", 16), page_size=a.get("page_size", 200),
                        max_bytes=a.get("max_bytes", 16 * 1024 * 1024), src=a.get("src"), kind=a.get("kind"))


def t_mark(a: dict) -> Any:
    return hub().mark(a["label"], a.get("data"))


def t_watch(a: dict) -> Any:
    args = {"stop": True} if a.get("stop") else {"sections": a.get("sections"), "every_s": a.get("every_s", 1)}
    return hub().call_client("watch", {k: v for k, v in args.items() if v is not None}, a.get("target", "*"), 15)


def _press(action: str, hold: float, player: str = "*") -> dict[str, Any]:
    raise ScenarioBlocked("Native input backend unavailable: console +action/-action is not a verified key press. No input sent.")


def t_press(a: dict) -> Any:
    return _press(a["action"], float(a.get("hold_s", 0.15)), a.get("player", "*"))


def t_sweep(a: dict) -> Any:
    return hub().sweep(a.get("player", "*"), a["kind"], ids=a.get("ids"), offset=int(a.get("offset", 0)),
                       limit=int(a.get("limit", 10)), keep=bool(a.get("keep", False)))


def t_catalog(a: dict) -> Any:
    return hub().catalog(a.get("table"), int(a.get("offset", 0)), int(a.get("limit", 500)))


def t_wiretap(a: dict) -> Any:
    return hub().wiretap(a.get("enabled"), a.get("detail"), a.get("include"), a.get("exclude"))


def t_logs(a: dict) -> Any:
    which = a.get("which", "server")
    override = os.environ.get(f"PIN_{str(which).upper()}_LOG_PATH")
    if override:
        path = Path(override)
    elif _stack is not None and which in ("server", "matrix", "client"):
        # The launched processes write here, independently of Serilog's retained historical files.
        # Never hide a missing current stream with output from another run, including after restart.
        if _stack.artifacts is None:
            return f"no owned {which} log: this stack has no artifacts directory"
        filename = {"server": "gameserver.stdout.log", "matrix": "matrix.stdout.log",
                    "client": _stack.client_log_name}[which]
        path = _stack.artifacts / filename
        if not path.is_file():
            return f"no owned {which} log file {path}; current process may not have started"
    else:
        path = {"server": _latest("master_*.log"), "matrix": _latest("matrix_*.log"),
                "client": CLIENT_LOG}.get(which)
    if path is None:
        return f"no {which} log found"
    return _tail(path, int(a.get("lines", 100)), a.get("grep"))


def t_run_scenarios(a: dict) -> Any:
    from .scenario import Runner, load_builtin, select

    load_builtin()
    defs = select(a.get("patterns") or [], a.get("tags") or [], () if a.get("all") else ("destructive", "slow", "exhaustive"))
    out = ROOT / "Tools" / "testdrive" / "runs" / ("mcp_" + time.strftime("%Y%m%dT%H%M%S"))
    if a.get("background"):
        # Round 22: long exhaustive runs outlive the MCP request (a reconnect of the stdio bridge killed the in-process
        # runner mid-sweep). Run the CLI runner as a detached process; follow it through <out>/report.md and progress files.
        import subprocess
        argv = [sys.executable, "-m", "Tools.testdrive", "run", "--out", str(out),
                "--connect-timeout", str(max(0, min(float(a.get("connect_timeout", 60)), 300)))]
        if a.get("all"):
            argv.append("--all")
        for tag in a.get("tags") or []:
            argv += ["--tag", str(tag)]
        if a.get("target"):
            argv += ["--target", str(a["target"])]
        if a.get("player"):
            argv += ["--player", str(a["player"])]
        for key, value in (a.get("params") or {}).items():
            argv += ["--param", f"{key}={json.dumps(value)}"]
        argv += [str(p) for p in (a.get("patterns") or [])]
        flags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0) | getattr(subprocess, "DETACHED_PROCESS", 0)
        out.mkdir(parents=True, exist_ok=True)
        log = open(out / "runner.log", "w", encoding="utf-8")
        proc = subprocess.Popen(argv, cwd=str(ROOT), stdout=log, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                                creationflags=flags)
        return {"started": proc.pid, "out": str(out), "report": str(out / "report.md"), "log": str(out / "runner.log")}
    summary = Runner(hub(), out, client_target=a.get("target"), player=a.get("player", "*"),
                     connect_timeout=max(0, min(float(a.get("connect_timeout", 60)), 300)),
                     params=a.get("params") or {}, log=lambda _m: None).run(defs)
    return {"status": summary["status"], "counts": summary["counts"], "report": str(out / "report.md"),
            "failures": [{"id": s["id"], "status": s["status"], "reason": s["reason"]} for s in summary["scenarios"]
                         if s["status"] not in ("PASS", "SKIP")]}


def _bindings(target: str) -> dict[str, Any]:
    return hub().call_client("keybindings", {}, target, 20) or {}


def _find_action(target: str, *needles: str) -> str | None:
    for category in _bindings(target).values():
        if isinstance(category, dict):
            for action in category:
                if all(n in str(action).lower() for n in needles):
                    return str(action)
    return None


def t_keybindings(a: dict) -> Any:
    return _bindings(a.get("target", "*"))


def t_nearby(a: dict) -> Any:
    return hub().nearby(a.get("player", "*"), float(a.get("radius", 100)), int(a.get("max", 100)))


def t_interactables(a: dict) -> Any:
    return hub().interactables(a.get("player", "*"))


def _observe(label: str, action: Callable[[], Any], seconds: float) -> dict[str, Any]:
    """Runs an action between two marks and returns what both sides did in between."""
    start = int(hub().mark(label + ":begin").get("seq", 0))
    value = action()
    time.sleep(seconds)
    end = int(hub().mark(label + ":end").get("seq", 0))
    from .qa_control import timeline_range
    page = timeline_range(hub(), start, end)
    entries = page["entries"]
    kinds: dict[str, int] = {}
    for e in entries:
        kinds[e["kind"]] = kinds.get(e["kind"], 0) + 1
    unhandled = sorted({e["kind"] for e in entries if e["kind"].startswith("c2s:") and (e.get("data") or {}).get("handled") is False})
    return {"result": value, "seq": [start, end], "what_happened": kinds, "unhandled_client_commands": unhandled,
            "timeline_complete": page["complete"], "potential_ring_gap": page["potential_ring_gap"],
            "timeline_pages": page["pages"], "gameplay_assertions_checked": False}


def t_interact(a: dict) -> Any:
    """Interact from the current position. Teleport requires an explicit fixture flag."""
    target, player = a.get("target", "*"), a.get("player", "*")
    if a.get("entity_id"):
        machine = next((m for m in hub().interactables(player) if str(m.get("entity_id")) == str(a["entity_id"])), None)
        if machine is None:
            return f"no interactable {a['entity_id']}"
        if a.get("fixture_teleport", False):
            hub().mark("fixture:teleport", {"entity": str(a["entity_id"]), "invalidates_natural_traversal": True})
            p = machine.get("position") or {}
            hub().admin(player, f"tp {float(p.get('x', 0)) + 1.5:.2f} {float(p.get('y', 0)):.2f} {float(p.get('z', 0)) + 0.5:.2f}")
            time.sleep(1.5)
    # The console has no "+Interact" key command: use the client's own interaction Lua API.
    args = {"entity": str(a["entity_id"])} if a.get("entity_id") else {}
    if a.get("api"):
        args["api"] = a["api"]
    out = _observe("interact", lambda: _client_try(target, "interact", args), float(a.get("observe_s", 3)))
    out["server_interaction"] = hub().snapshot(player, ["interaction"]).get("interaction")
    out["fixture_teleport_used"] = a.get("fixture_teleport", False)
    out["natural_traversal_assertions_checked"] = False
    return out


def _client_try(target: str, op: str, args: dict) -> Any:
    try:
        return hub().call_client(op, args, target, 20)
    except ClientCommandError as exc:
        raise ScenarioBlocked(f"Client action refused: {exc.error}") from exc


def t_client_api(a: dict) -> Any:
    """Members of an engine Lua namespace in this client build (what client_call can use)."""
    return hub().call_client("api", {"ns": a.get("ns", "Player")}, a.get("target", "*"), 20)


def t_use_skill(a: dict) -> Any:
    """Presses an ability key like a player (slot 1-4, or an action name) and reports both sides' reaction."""
    target = a.get("target", "*")
    args = {"item": a["item"]} if a.get("item") else {"slot": int(a.get("slot", 1))}
    out = _observe("skill", lambda: _client_try(target, "activate", args), float(a.get("observe_s", 2)))
    out["used"] = args
    out["server_abilities"] = hub().snapshot(a.get("player", "*"), ["abilities"]).get("abilities")
    return out


def t_fire(a: dict) -> Any:
    target = a.get("target", "*")
    action = a.get("action") or _find_action(target, "fire") or _find_action(target, "attack")
    if not action:
        return "no fire key binding found"
    out = _observe("fire", lambda: _press(action, float(a.get("hold_s", 1.0)), a.get("player", "*")),
                   float(a.get("observe_s", 2)))
    out["action"] = action
    return out


def t_move(a: dict) -> Any:
    """Holds a movement action (forward/back/left/right/jump/sprint...) for N seconds; reports positions on both sides."""
    target, player = a.get("target", "*"), a.get("player", "*")
    direction = str(a.get("direction", "forward")).lower()
    action = a.get("action") or _find_action(target, direction)
    if not action:
        return f"no key binding containing '{direction}'"
    before = {"server": hub().snapshot(player).get("position"), "client": hub().call_client("call", {"fn": "Player.GetPosition"}, target, 15)}
    out = _observe("move", lambda: _press(action, float(a.get("seconds", 1.5)), player), 1.0)
    out["before"] = before
    out["after"] = {"server": hub().snapshot(player).get("position"), "client": hub().call_client("call", {"fn": "Player.GetPosition"}, target, 15)}
    out["action"] = action
    return out


def t_teleport(a: dict) -> Any:
    return _observe("teleport", lambda: hub().admin(a.get("player", "*"), f"tp {a['x']} {a['y']} {a['z']}"), float(a.get("observe_s", 3)))


def t_observe(a: dict) -> Any:
    """Runs one client op or admin command and returns everything client and server did during observe_s seconds."""
    if a.get("admin"):
        return _observe("observe", lambda: hub().admin(a.get("player", "*"), a["admin"]), float(a.get("observe_s", 3)))
    return _observe("observe", lambda: hub().call_client(a["op"], a.get("args") or {}, a.get("target", "*"), 30),
                    float(a.get("observe_s", 3)))


def t_consistency(a: dict) -> Any:
    """Quick client<->server agreement check (identity, position, vitals, progression, missions, protocol)."""
    return t_run_scenarios({"patterns": ["tandem.identity", "tandem.position", "tandem.vitals", "tandem.progression",
                                         "tandem.missions", "protocol.traffic", "protocol.unhandled"],
                            "target": a.get("target"), "player": a.get("player", "*")})


def t_screenshot(a: dict) -> Any:
    from .evidence import acquire_screenshot
    if not a.get("target") or a["target"] == "*":
        raise ValueError("screenshot requires an exact target and isolated screenshot directories")
    if not a.get("directories"):
        raise ValueError("explicit screenshot directories are required; acknowledgment alone is not evidence")
    exact_id = a["target"].removeprefix("agent:")
    if not any(agent.get("id") == exact_id for agent in hub().agents()):
        raise ValueError("screenshot target must be an active exact agent id")
    value = acquire_screenshot(lambda: hub().call_client("screenshot", {"width": a.get("width", 1280), "height": a.get("height", 720)},
                               "agent:" + exact_id, 20), a["directories"], timeout_seconds=a.get("timeout", 10),
                               include_base64=a.get("include_image", True))
    media = value["evidence"].pop("image_content", None)
    value["target"] = a["target"]
    value["trigger_contract"] = {"api": "System.TakeScreenshot", "output": "ON_SUPPORT_SCREENSHOT",
                                 "file_output_guaranteed": False}
    value["attribution"] = "caller must isolate screenshot directories per client; filesystem does not prove target identity"
    return MediaResult(value, media)


def t_game_capture(a: dict) -> Any:
    from .game_capture import capture
    meta, image = capture(a.get("process") or "FirefallClient.exe", int(a.get("max_width") or 1280), a.get("crop"),
                          a.get("label") or "", a.get("include_image", True), a.get("backend") or "printwindow")
    return MediaResult(meta, image)


def t_game_input(a: dict) -> Any:
    from .native_input import run
    return {"done": run(a["actions"], a.get("process") or "FirefallClient.exe"),
            "note": "verify the effect with snapshot/game_capture; key names are physical positions (w = Z on AZERTY)"}


class MediaResult:
    def __init__(self, metadata, image):
        self.metadata, self.image = metadata, image


def t_hub_register(a):
    from urllib.parse import urlparse
    name, url = a["name"], a["url"]
    if not re.fullmatch(r"[A-Za-z0-9_-]{1,40}", name) or name == "default":
        raise ValueError("invalid hub name")
    parsed = urlparse(url)
    if parsed.scheme not in ("http", "https") or parsed.hostname not in ("localhost", "127.0.0.1", "::1") or parsed.username or parsed.query or parsed.fragment:
        raise ValueError("only explicit loopback hub URLs without credentials/query are supported")
    token = os.environ.get(a["token_env"], "")
    if not token:
        raise ValueError("hub token environment variable is missing")
    with _qa_lock:
        if len(_endpoints) >= 16 and name not in _endpoints:
            raise ValueError("maximum 16 named hubs")
        _endpoints[name] = Hub(url, token)
    return {"name": name, "registered": True, "runtime_checked": False}


def t_batch(a):
    from .qa_control import batch_clients
    return batch_clients(resolve_hub, a["actions"], float(a.get("timeout", 30)))


def t_log_read(a):
    from .evidence import read_log_chunk
    return read_log_chunk(a["path"], a.get("cursor"), a.get("max_bytes", 65536))


def t_evidence_file(a):
    from .evidence import file_evidence
    value = file_evidence(a["path"], include_base64=a.get("include_image", True), allowed_roots=a["allowed_roots"])
    return MediaResult(value, value.pop("image_content", None))


def t_qa_capabilities(a):
    return {"validation": "STATIC_ONLY_NOT_RUNTIME_CERTIFIED",
            "implemented": ["exact-agent batch dispatch with individual results and dispatch skew", "named loopback hubs", "image artifacts and hashes", "incremental logs with rotation/loss", "paginated timeline", "opt-in bounded UDP impairment proxy", "Windows native input and PID-targeted window capture backends"],
            "native_input": {
                "implemented_backend": "Windows SendInput hardware scan codes and relative mouse",
                "tool": "game_input", "runtime_verified": False,
                "concurrent_foreground_clients_supported": False,
                "limitation": "Windows has one foreground window; focusing clients serially does not prove simultaneous native input",
                "required_verification": ["snapshot", "game_capture", "paired client/server logs", "observed world-state effect for the exact participant"],
                "acceptance_is_gameplay_success": False},
            "capture": {
                "tool": "game_capture", "backends": ["printwindow", "desktop"],
                "runtime_verified": False,
                "limitations": ["PrintWindow may return stale DirectX frames", "desktop capture requires a visible unobstructed target window"],
                "required_verification": ["inspect saved image", "verify PID/window identity", "correlate timestamp with client/server state"]},
            "client_runtime_apis": {
                "inventory": "client_op info and agent sync runtime_apis fields",
                "console": "requires System.BufferCommand in the selected sandbox; may be unavailable",
                "support_screenshot": "System.TakeScreenshot requires two positive dimensions and emits ON_SUPPORT_SCREENSHOT",
                "screenshot_file_output_guaranteed": False,
                "file_watch_tool": "screenshot is experimental: waits for independently validated fresh files; support event acknowledgment may time out without a file"},
            "not_available": ["same-server-tick input barrier", "GPU/VRAM/frame profiler", "structured NPC brain/path trace", "zone resource teardown counters", "per-shot measured RTT and rewind decision trace"],
            "prerequisites": ["running compatible hub and client agent", "isolated log and screenshot paths per participant", "proxy routing configured and verified independently", "content inventory mapped to executable assertions"],
            "all_release_tests_executable": False, "tests_executed_by_this_audit": False}


_network_proxies = {}


def t_network_start(a):
    from .network_impairment import ImpairmentProfile, UdpImpairmentProxy
    name = a["name"]
    if not re.fullmatch(r"[A-Za-z0-9_-]{1,40}", name):
        raise ValueError("invalid proxy name")
    with _qa_lock:
        if name in _network_proxies or len(_network_proxies) >= 16:
            raise ValueError("proxy exists or maximum 16 proxies reached; stop existing proxy first")
        proxy = UdpImpairmentProxy(a["upstream_host"], a["upstream_port"],
            listen_host=a.get("listen_host", "127.0.0.1"), listen_port=a.get("listen_port", 0),
            client_to_server=ImpairmentProfile(**a.get("client_to_server", {})),
            server_to_client=ImpairmentProfile(**a.get("server_to_client", {})), seed=a.get("seed", 0),
            max_queue_packets=a.get("max_queue_packets", 4096), max_queue_bytes=a.get("max_queue_bytes", 8388608))
        result = proxy.start()
        _network_proxies[name] = proxy
    return result


def t_network_status(a):
    with _qa_lock:
        return {name: proxy.status() for name, proxy in _network_proxies.items() if not a.get("name") or name == a["name"]}


def t_network_stop(a):
    with _qa_lock:
        proxy = _network_proxies[a["name"]]
        result = proxy.stop()
        del _network_proxies[a["name"]]
    return result


def t_timeline_range(a):
    from .qa_control import timeline_range
    return timeline_range(hub(), a.get("since", 0), a.get("until"), a.get("max_pages", 16), a.get("page_size", 1000))


def t_qa_inventory(a):
    from .qa_control import plan_inventory
    return plan_inventory(a["path"], a.get("offset", 0), a.get("limit", 200))


def t_ui_state(a: dict) -> Any:
    return hub().call_client("snapshot", {"sections": ["ui", "target", "identity", "zone"]}, a.get("target", "*"), 20)


def _schema(props: dict[str, Any], required: list[str] | None = None) -> dict[str, Any]:
    return {"type": "object", "properties": props, "required": required or []}


S = {"type": "string"}
I = {"type": "integer"}
A = {"type": "array"}
O = {"type": "object"}
B = {"type": "boolean"}
N = {"type": "number"}

TOOLS: dict[str, tuple[str, dict[str, Any], Callable[[dict], Any]]] = {
    "status": ("Hub, shards, connected players and client agents.", _schema({}), t_status),
    "client_call": ("Call a client Lua API function in the running game (e.g. Player.GetPosition) and return its values.",
                    _schema({"fn": S, "args": A, "target": S, "timeout": N}, ["fn"]), t_client_call),
    "client_op": ("Run any TestDrive agent op on the client: ping, info, snapshot, calls, keybindings, bind_key, slash, chat, "
                  "console, screenshot, ui_event, post_message, reload_ui, subscribe, config, wait_event, sleep, press, watch.",
                  _schema({"op": S, "args": O, "target": S, "timeout": N}, ["op"]), t_client_op),
    "client_eval": ("Run Lua code inside the client UI (needs loadstring in the client sandbox).",
                    _schema({"code": S, "target": S}, ["code"]), t_client_eval),
    "snapshot": ("Authoritative server state of the character and, side by side, the client's view of it.",
                 _schema({"player": S, "include": A, "client": B, "sections": A}), t_snapshot),
    "inspect": ("Reflectively read live server objects: root player|character|inventory|shard, dotted path, depth.",
                _schema({"player": S, "root": S, "path": S, "depth": I}), t_inspect),
    "admin": ("Run server admin commands as the character (tp, hurtme, healme, killme, respawn, createitem, npc, vehicle, "
              "deployable, mission, worldevent, titan, warfront, applyeffect, zone, ...).\n\n"
              "Example usage:\n```json\n{\n  \"commands\": [\"healme\", \"createitem 10 1\"]\n}\n```",
              _schema({"commands": {"type": ["array", "string"]}, "player": S}, ["commands"]), t_admin),
    "server_eval": ("Evaluate arbitrary C# code in the GameServer memory space. Gives full system access.",
                    _schema({"code": S}, ["code"]), t_server_eval),
    "timeline": ("Unified client+server timeline (client events, server EventBus, protocol messages, fixtures). "
                 "Continues from the last delivered event; reply size is bounded without skipping its tail. "
                 "Use timeline_export for a single oversized event. wait_ms long-polls; filter with src/kind prefixes.\n\n"
                 "Protocol wiretap entries use src='wire', kind='c2s:' or 's2c:'; server is the gameplay EventBus source. "
                 "Example usage:\n```json\n{\n  \"src\": \"wire\",\n  \"kind\": \"c2s:\",\n  \"wait_ms\": 5000\n}\n```",
                 _schema({"since": I, "limit": I, "src": S, "kind": S, "wait_ms": I, "cursor_id": S}), t_timeline),
    "timeline_export": ("Export whole diagnostic events since < seq < until to a unique workspace JSONL artifact. "
                        "Returns hash, continuation cursor, byte/page limits and explicit completeness/gap flags. "
                        "Does not consume the timeline read cursor or certify gameplay.",
                        _schema({"since": I, "until": I, "max_pages": I, "page_size": I, "max_bytes": I,
                                 "src": S, "kind": S}, ["since", "until"]), t_timeline_export),
    "mark": ("Put a labelled marker in the timeline (to delimit an experiment).", _schema({"label": S, "data": O}, ["label"]), t_mark),
    "watch": ("Stream a client snapshot every N seconds into the timeline as event PINTD_WATCH (stop=true to stop).\n\n"
              "Example usage:\n```json\n{\n  \"sections\": [\"ui\", \"target\"],\n  \"every_s\": 0.5\n}\n```",
              _schema({"sections": A, "every_s": N, "stop": B}), t_watch),
    "press": ("Send '+action'/'-action' to the client console (NOTE: stock Firefall answers 'Unknown command' for key "
              "actions; prefer use_skill / interact / client_call).",
              _schema({"action": S, "hold_s": N}, ["action"]), t_press),
    "sweep": ("Exercise static DB ids of one kind (ability, item, vehicle, deployable, npc, thumper) on the character and "
              "undo them; returns per-id outcome/exception.\n\n"
              "Example usage:\n```json\n{\n  \"kind\": \"item\",\n  \"ids\": [1001, 1002]\n}\n```",
              _schema({"kind": S, "ids": A, "offset": I, "limit": I, "keep": B}, ["kind"]), t_sweep),
    "catalog": ("Static DB tables and their ids (sweep kinds or raw table names).", _schema({"table": S, "offset": I, "limit": I}), t_catalog),
    "wiretap": ("Read or change the protocol tap (enabled, detail 0-2, include/exclude name filters).",
                _schema({"enabled": B, "detail": I, "include": A, "exclude": A}), t_wiretap),
    "logs": ("Tail server, matrix or client logs, optionally filtered by a substring. Explicit PIN_*_LOG_PATH overrides "
             "win; otherwise reads the current owned stack's stdout (including client restarts). Historical logs are "
             "used only without an owned stack. Missing current logs are reported without historical fallback.",
             _schema({"which": S, "lines": I, "grep": S}), t_logs),
    "keybindings": ("The client's key bindings (action names usable with press / use_skill / move).", _schema({}), t_keybindings),
    "nearby": ("Entities around the character on the server (NPCs, vehicles, deployables, props, players) with distance.",
               _schema({"radius": N, "max": I, "player": S}), t_nearby),
    "interactables": ("Every terminal / machine / vendor / mission giver of the zone.", _schema({"player": S}), t_interactables),
    "interact": ("Go next to an interactable (entity_id, optional) and interact through the client's own interaction API "
                 "(Player.BeginInteraction...); returns what both sides did.\n\n"
                 "Example usage:\n```json\n{\n  \"entity_id\": \"12345\",\n  \"observe_s\": 5.0\n}\n```",
                 _schema({"entity_id": S, "api": S, "observe_s": N}), t_interact),
    "use_skill": ("Use an ability slot (1-8) or an item/ability module (item = sdb id) from the client as the HUD does "
                  "(Player.ActivateTech) and return both sides' reaction.",
                  _schema({"slot": I, "item": I, "observe_s": N}), t_use_skill),
    "client_api": ("List the functions an engine Lua namespace (Player, Game, System, ...) exposes in this client build.",
                   _schema({"ns": S}), t_client_api),
    "fire": ("Hold the fire key for hold_s seconds; returns combat traffic and server events.", _schema({"hold_s": N, "action": S}), t_fire),
    "move": ("Hold a movement key (forward/back/left/right/jump/sprint...) for N seconds; positions before/after on both sides.",
             _schema({"direction": S, "seconds": N, "action": S}), t_move),
    "teleport": ("Teleport the character (server) and observe how both sides react.", _schema({"x": N, "y": N, "z": N}, ["x", "y", "z"]), t_teleport),
    "observe": ("Run one client op or one admin command and return everything client and server did meanwhile.",
                _schema({"op": S, "args": O, "admin": S, "observe_s": N}), t_observe),
    "consistency": ("Quick client<->server agreement check (identity, position, vitals, progression, missions, protocol).",
                    _schema({}), t_consistency),
    "screenshot": ("Experimental support-image request followed by fresh-file evidence watch. System.TakeScreenshot emits ON_SUPPORT_SCREENSHOT and does not guarantee a saved file; this tool may time out. Use game_capture for PID-targeted desktop/window artifacts.", _schema({"width": I, "height": I}), t_screenshot),
    "ui_state": ("Client UI/input/target/zone state.", _schema({}), t_ui_state),
    "stack_start": ("Start the servers (TestDrive on) and the real client, wait until the character is in the world.",
                    _schema({"client": B, "wiretap": B, "config": S, "world_timeout": N}), t_stack_start),
    "stack_stop": ("Stop the servers and client started with stack_start.", _schema({}), t_stack_stop),
    "stack_status": ("Processes started from the MCP (exit codes, client crash reason, client memory) and the release run.",
                     _schema({}), t_stack_status),
    "client_add": ("Launch another real client on its own test account and character (created if missing) and wait until "
                   "it is in the world as that character. For multiplayer tests; target it with player=<character>.",
                   _schema({"label": S, "account": S, "password": S, "character": S, "frame": I, "wait_world": B,
                            "world_timeout": N}), t_client_add),
    "client_restart": ("Relaunch the client of the MCP-started stack and wait until it is back in the world.",
                       _schema({"world_timeout": N}), t_client_restart),
    "processes": ("Memory, CPU and start time of FirefallClient, GameServer, MatrixServer and WebHostManager.",
                  _schema({}), t_processes),
    "kill_all": ("Stop every PIN process (release run, orchestrator, servers, client), wherever it was started.",
                 _schema({}), t_kill_all),
    "release_run": ("Run the full release pipeline (build, unit tests, preflight, every live scenario with client crash "
                    "recovery) in its own console; follow it with timeline / logs / stack_status.", _schema({}), t_release_run),
    "run_scenarios": ("Run TestDrive scenarios now (patterns/tags; all=true includes destructive/slow/exhaustive) and "
                      "return the failures. background=true starts a detached runner (use it for exhaustive sweeps) and returns its run folder.\n\n"
                      "Example usage:\n```json\n{\n  \"patterns\": [\"tandem.position\", \"protocol.*\"]\n}\n```",
                      _schema({"patterns": A, "tags": A, "all": B, "params": O, "target": S,
                               "player": S, "connect_timeout": N, "background": B}), t_run_scenarios),
}


# Every client convenience tool exposes the selector already used by its handler.
for _name in ("snapshot", "watch", "keybindings", "interact", "use_skill", "client_api", "fire", "move", "observe", "consistency", "screenshot", "ui_state"):
    TOOLS[_name][1]["properties"]["target"] = S
for _name in ("press", "sweep", "interact", "use_skill", "fire", "move", "teleport", "observe", "consistency"):
    TOOLS[_name][1]["properties"]["player"] = S
for _name, (_description, _input, _handler) in TOOLS.items():
    _input["properties"]["hub"] = S
TOOLS["timeline"][1]["properties"]["cursor_id"] = S
TOOLS["inspect"][1]["properties"]["max_items"] = I
TOOLS["interact"][1]["properties"]["fixture_teleport"] = B
TOOLS["interact"] = ("Interact from the current position without moving. fixture_teleport=true explicitly invalidates natural traversal evidence.", TOOLS["interact"][1], t_interact)
TOOLS["kill_all"] = ("Stop only the client/server/release processes owned by this MCP, preserving other QA sessions.", TOOLS["kill_all"][1], t_kill_all)
for _name in ("press", "fire", "move"):
    TOOLS[_name] = ("BLOCKED: verified native keyboard/mouse backend is unavailable. Console commands do not establish player input.", TOOLS[_name][1], TOOLS[_name][2])
TOOLS["screenshot"][1]["properties"].update({"directories": {"type": "array", "items": S, "minItems": 1, "maxItems": 16}, "timeout": N, "include_image": B})
TOOLS["screenshot"][1]["required"] = ["target", "directories"]
TOOLS["game_input"] = ("Real player input to the game window (SendInput hardware scan codes after focusing it): keys, "
                       "mouse buttons and mouse-look. actions: [{key:'w',hold:2}, {keys:['shift','w'],hold:3}, {key:'space'}, "
                       "{mouse:'left',hold:0.5}, {look:[dx,dy]}, {wait:1}]. Key names are physical (QWERTY) positions.",
                       _schema({"actions": {"type": "array", "items": O, "minItems": 1, "maxItems": 64}, "process": S, "hub": S},
                               ["actions"]), t_game_input)
TOOLS["game_capture"] = ("Capture the real game window with backend=printwindow (may be stale for DirectX) or desktop "
                         "(requires target foreground, restored, on-screen; never focuses automatically) and return the "
                         "image: UI, HUD, what is on screen. Saved under Tools/testdrive/runs/captures. "
                         "crop=[x0,y0,x1,y1] in window pixels, max_width downsamples (default 1280).",
                         _schema({"max_width": I, "crop": {"type": "array", "items": I, "minItems": 4, "maxItems": 4},
                                  "label": S, "include_image": B, "process": S, "backend": {"type": "string", "enum": ["printwindow", "desktop"]}, "hub": S}), t_game_capture)
TOOLS.update({
    "qa_capabilities": ("Static capability inventory; explicitly lists unavailable backends. Does not run tests.", _schema({}), t_qa_capabilities),
    "qa_inventory": ("Read and paginate numbered QA obligations with source hash. Does not execute or infer PASS; atomic variants require expansion.", _schema({"path": S, "offset": I, "limit": I}, ["path"]), t_qa_inventory),
    "hub_register": ("Register a named loopback hub using a token from an environment variable; no connection made.", _schema({"name": S, "url": S, "token_env": S}, ["name", "url", "token_env"]), t_hub_register),
    "client_batch": ("Concurrent dispatch to 1..32 exact agents across named hubs. ACK is not gameplay success; same tick is not guaranteed.", _schema({"actions": {"type": "array", "items": O, "minItems": 1, "maxItems": 32}, "timeout": N}, ["actions"]), t_batch),
    "log_read": ("Incremental per-process log read with explicit caller cursor, rotation and loss accounting; common secrets redacted.", _schema({"path": S, "cursor": O, "max_bytes": I}, ["path"]), t_log_read),
    "evidence_image": ("Read an image artifact within explicit roots, dimensions/hash and MCP image. Pixel review remains pending.", _schema({"path": S, "allowed_roots": {"type": "array", "items": S, "minItems": 1}, "include_image": B}, ["path", "allowed_roots"]), t_evidence_file),
    "timeline_range": ("Paginate a bounded timeline range and report potential gaps/incomplete collection.", _schema({"hub": S, "since": I, "until": I, "max_pages": I, "page_size": I}), t_timeline_range),
    "network_start": ("Explicitly start an owned loopback UDP relay for one routed client. Does not configure the game endpoint or prove lag compensation.", _schema({"name": S, "upstream_host": S, "upstream_port": I, "listen_host": S, "listen_port": I, "client_to_server": O, "server_to_client": O, "seed": I, "max_queue_packets": I, "max_queue_bytes": I}, ["name", "upstream_host", "upstream_port"]), t_network_start),
    "network_status": ("Inspect owned UDP relay counters, queue limits and routing limitations.", _schema({"name": S}), t_network_status),
    "network_stop": ("Stop only a named owned UDP relay and discard queued packets with accounting.", _schema({"name": S}, ["name"]), t_network_stop),
})


def _validate_input(value, schema, path="arguments"):
    """Validate the JSON-schema subset advertised here, before invoking any tool."""
    kinds = schema.get("type")
    kinds = kinds if isinstance(kinds, list) else [kinds] if kinds else []
    checks = {"object": isinstance(value, dict), "array": isinstance(value, list),
              "string": isinstance(value, str), "boolean": isinstance(value, bool),
              "integer": isinstance(value, int) and not isinstance(value, bool),
              "number": isinstance(value, (int, float)) and not isinstance(value, bool)}
    if kinds and not any(checks.get(k, False) for k in kinds):
        raise ValueError(f"{path}: wrong value type")
    if isinstance(value, (int, float)) and not isinstance(value, bool) and not math.isfinite(value):
        raise ValueError(f"{path}: finite numeric value required")
    if isinstance(value, dict):
        for key in schema.get("required", []):
            if key not in value:
                raise ValueError(f"{path}.{key}: required")
        for key, item in value.items():
            props = schema.get("properties", {})
            if key in props:
                _validate_input(item, props[key], f"{path}.{key}")
    if isinstance(value, list):
        if len(value) < schema.get("minItems", 0) or len(value) > schema.get("maxItems", 100000):
            raise ValueError(f"{path}: invalid item count")
        for item in value:
            _validate_input(item, schema.get("items", {}), path+"[]")


# --------------------------------------------------------------------------------------------- JSON-RPC
def _ok(msg_id: Any, result: Any) -> dict[str, Any]:
    return {"jsonrpc": "2.0", "id": msg_id, "result": result}


def _err(msg_id: Any, code: int, message: str) -> dict[str, Any]:
    return {"jsonrpc": "2.0", "id": msg_id, "error": {"code": code, "message": message}}


def dispatch(message: Any) -> dict[str, Any] | None:
    """Answers one JSON-RPC message (None for notifications). Shared by the stdio and HTTP transports."""
    if not isinstance(message, dict):
        return _err(None, -32600, "invalid request")
    method, msg_id = message.get("method"), message.get("id")
    if message.get("jsonrpc") != "2.0" or not isinstance(method, str) or isinstance(msg_id, (dict, list, bool)):
        return _err(None, -32600, "invalid request")
    params = message.get("params", {})
    if not isinstance(params, dict):
        return _err(msg_id, -32602, "params must be an object") if "id" in message else None
    if "id" not in message:
        return None
    if method == "initialize":
        return _ok(msg_id, {"protocolVersion": PROTOCOL,
                            "capabilities": {"tools": {}},
                            "serverInfo": {"name": "pin-testdrive", "version": "1.1"},
                            "instructions": "Drive the real Firefall client and the PIN server together. Start with status; "
                                            "use observe / mark + timeline to see both sides of an action; snapshot compares them."})
    if method == "ping":
        return _ok(msg_id, {})
    if method == "tools/list":
        return _ok(msg_id, {"tools": [{"name": n, "description": d, "inputSchema": sch} for n, (d, sch, _) in TOOLS.items()]})
    if method == "tools/call":
        if not isinstance(params.get("name"), str) or not isinstance(params.get("arguments", {}), dict):
            return _err(msg_id, -32602, "tool name must be a string and arguments must be an object")
        entry = TOOLS.get(params.get("name"))
        if entry is None:
            return _err(msg_id, -32602, f"unknown tool {params.get('name')}")
        scope = None
        try:
            args = params.get("arguments") or {}
            _validate_input(args, entry[1])
            scope = _hub_scope.set(args.get("hub", "default"))
            value = entry[2](args)
            if isinstance(value, MediaResult):
                content = [{"type": "text", "text": json.dumps(value.metadata, ensure_ascii=False, default=str)}]
                if value.image is not None:
                    content.append(value.image)
                return _ok(msg_id, {"content": content})
            text = value if isinstance(value, str) else json.dumps(value, indent=1, ensure_ascii=False, default=str)
            if len(text) > 200_000:
                return _ok(msg_id, {"content": [{"type": "text", "text": "Result exceeds 200000 characters; use smaller pages/limits. Operation may already have executed; do not blindly retry mutations."}], "isError": True})
            return _ok(msg_id, {"content": [{"type": "text", "text": text}]})
        except (LaunchError, ScenarioBlocked, HubError, ClientCommandError, KeyError, ValueError, TypeError, OSError, RuntimeError) as exc:
            from .evidence import redact_credentials
            return _ok(msg_id, {"content": [{"type": "text", "text": redact_credentials(f"{type(exc).__name__}: {exc}")}], "isError": True})
        finally:
            if scope is not None:
                _hub_scope.reset(scope)
    return _err(msg_id, -32601, f"method not found: {method}")


def handle(message: dict[str, Any]) -> None:
    reply = dispatch(message)
    if reply is not None:
        # ASCII JSON remains valid UTF-8 and preserves Unicode via escapes even when Windows
        # redirected stdout uses a legacy code page. Encoding failures must not become parse errors.
        sys.stdout.write(json.dumps(reply, ensure_ascii=True, default=str) + "\n")
        sys.stdout.flush()


def main_stdio() -> int:
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            handle(json.loads(line))
        except ValueError:
            sys.stdout.write(json.dumps(_err(None, -32700, "parse error")) + "\n")
            sys.stdout.flush()
    return 0


# --------------------------------------------------------------------------------------------- HTTP (remote clients)
def make_http_server(host: str, port: int, secret: str):
    """MCP over HTTP for clients that only accept remote servers (ChatGPT connectors, web apps):
      * Streamable HTTP: POST /<secret>/mcp  (JSON-RPC in, JSON out)
      * legacy SSE:      GET  /<secret>/sse  then POST /<secret>/messages?session_id=...
    The secret path segment is the only protection: anyone with the URL controls the game server and client."""
    import queue
    import uuid
    from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
    from urllib.parse import parse_qs, urlparse

    sessions: dict[str, "queue.Queue[str]"] = {}
    prefix = "/" + secret.strip("/")

    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, fmt: str, *args: Any) -> None:
            sys.stderr.write("[pin-testdrive mcp] " + (fmt % args) + "\n")

        def _cors(self) -> None:
            self.send_header("Access-Control-Allow-Origin", "*")
            self.send_header("Access-Control-Allow-Headers", "Content-Type, Authorization, Mcp-Session-Id, Mcp-Protocol-Version")
            self.send_header("Access-Control-Allow-Methods", "GET, POST, OPTIONS, DELETE")

        def _send(self, status: int, body: bytes = b"", ctype: str = "application/json", extra: dict[str, str] | None = None) -> None:
            self.send_response(status)
            self._cors()
            self.send_header("Content-Type", ctype)
            self.send_header("Content-Length", str(len(body)))
            for k, v in (extra or {}).items():
                self.send_header(k, v)
            self.end_headers()
            self.wfile.write(body)

        def _route(self) -> str | None:
            path = urlparse(self.path).path.rstrip("/")
            if not path.startswith(prefix + "/") and path != prefix:
                return None
            return path[len(prefix):] or "/"

        def do_OPTIONS(self) -> None:
            self._send(204, ctype="text/plain")

        def do_DELETE(self) -> None:
            self._send(200 if self._route() else 404)

        def do_GET(self) -> None:
            route = self._route()
            if route is None:
                self._send(404, b'{"error":"not found"}')
                return
            if route != "/sse":
                self._send(405, b'{"error":"use POST /mcp, or GET /sse for the legacy transport"}')
                return
            session = uuid.uuid4().hex
            q: "queue.Queue[str]" = queue.Queue()
            sessions[session] = q
            self.send_response(200)
            self._cors()
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-cache")
            self.send_header("Connection", "keep-alive")
            self.end_headers()
            try:
                self.wfile.write(f"event: endpoint\ndata: {prefix}/messages?session_id={session}\n\n".encode())
                self.wfile.flush()
                while True:
                    try:
                        data = q.get(timeout=15)
                        self.wfile.write(f"event: message\ndata: {data}\n\n".encode())
                    except queue.Empty:
                        self.wfile.write(b": keep-alive\n\n")
                    self.wfile.flush()
            except (BrokenPipeError, ConnectionError, OSError):
                pass
            finally:
                sessions.pop(session, None)

        def do_POST(self) -> None:
            route = self._route()
            if route not in ("/mcp", "/messages"):
                self._send(404, b'{"error":"not found"}')
                return
            q = None
            if route == "/messages":
                session = (parse_qs(urlparse(self.path).query).get("session_id") or [""])[0]
                q = sessions.get(session)
                if q is None:
                    self._send(404, b'{"error":"unknown session"}')
                    return
            try:
                length = int(self.headers.get("Content-Length") or 0)
            except ValueError:
                self._send(400, b'{"error":"invalid content length"}')
                return
            if length < 0 or length > 2_000_000:
                self._send(413, b'{"error":"request too large"}')
                return
            raw = self.rfile.read(length) if length else b""
            try:
                payload = json.loads(raw or b"null")
            except ValueError:
                self._send(400, json.dumps(_err(None, -32700, "parse error")).encode())
                return
            messages = payload if isinstance(payload, list) else [payload]
            replies = [r for r in (dispatch(m) for m in messages) if r is not None]
            if not messages:
                replies = [_err(None, -32600, "invalid request")]
            if route == "/messages":
                for r in replies:
                    q.put(json.dumps(r, ensure_ascii=False, default=str))
                self._send(202, b"", "text/plain")
                return
            if route != "/mcp":
                self._send(404, b'{"error":"not found"}')
                return
            if not replies:
                self._send(202, b"", "text/plain")
                return
            body = json.dumps(replies if isinstance(payload, list) else replies[0], ensure_ascii=False, default=str).encode()
            session_header = {"Mcp-Session-Id": self.headers.get("Mcp-Session-Id") or uuid.uuid4().hex}
            self._send(200, body, "application/json", session_header)

    server = ThreadingHTTPServer((host, port), Handler)
    server.daemon_threads = True
    return server


def main(argv: list[str] | None = None) -> int:
    import argparse
    import secrets

    parser = argparse.ArgumentParser(prog="python -m Tools.testdrive.mcp_server",
                                     description="PIN TestDrive MCP server (stdio by default, --http for remote clients)")
    parser.add_argument("--http", action="store_true", help="serve MCP over HTTP (Streamable HTTP + legacy SSE)")
    parser.add_argument("--host", default="127.0.0.1", help="listen address (keep 127.0.0.1 and use a tunnel)")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--secret", default=os.environ.get("PIN_MCP_SECRET"),
                        help="secret path segment (default: PIN_MCP_SECRET or a random one printed at start)")
    args = parser.parse_args(argv)
    if not args.http:
        return main_stdio()
    secret = args.secret or secrets.token_urlsafe(24)
    server = make_http_server(args.host, args.port, secret)
    base = f"http://{args.host}:{args.port}/{secret}"
    print("PIN TestDrive MCP over HTTP (development/test only; anyone with this URL controls the game):", flush=True)
    print(f"  Streamable HTTP : {base}/mcp", flush=True)
    print(f"  SSE (legacy)    : {base}/sse", flush=True)
    print(f"Expose it with a tunnel, e.g.  ngrok http {args.port}  or  cloudflared tunnel --url http://127.0.0.1:{args.port}", flush=True)
    print(f"then give ChatGPT  https://<tunnel host>/{secret}/mcp  (or /sse).", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())

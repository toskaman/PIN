"""In-process stand-in for the GameServer TestDrive hub and a simulated world, for offline orchestrator tests.

``FakeHub`` mirrors the routes and semantics of UdpHosts/GameServer/Systems/TestDrive/TestDriveHub.cs
(token check, command queue with selectors and expiry, agent sync long-poll, sequenced timeline with
long-poll and filters, marks, player snapshot/admin). ``FakeWorld`` holds one character whose server state
changes through admin fixtures and whose client view follows through events, like the real client would.
``SimAgent`` is a Python client agent (lib_PINTestDrive.lua semantics) with knobs to inject desyncs.
"""
from __future__ import annotations

import json
import threading
import time
import urllib.parse
import urllib.request
from collections import deque
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any, Callable

GUID_MASK = 0xFFFFFFFFFFFFFF00


def masked(value: Any) -> int:
    try:
        return int(str(value)) & GUID_MASK
    except (TypeError, ValueError):
        return 0


# ------------------------------------------------------------------------------------------------ world
class FakeWorld:
    def __init__(self, hub: "FakeHub"):
        self.hub = hub
        self.guid = 0x0123456789ABCD42          # server guid; the client reports a different low byte
        self.client_guid = self.guid ^ 0x17
        self.name = "Tester"
        self.zone = 448
        self.position = [100.0, 200.0, 50.0]
        self.health = 1000
        self.max_health = 1000
        self.alive = True
        self.level = 30
        self.active_mission = 1234
        self.completed = [11, 12]
        self.inventory: dict[str, int] = {"86154": 1}
        self.status = "Playing"
        # client view (follows the server through "network" updates)
        self.client_position = list(self.position)
        self.client_health = self.health
        self.client_alive = True
        self.client_inventory = dict(self.inventory)
        self.client_missions = [self.active_mission, 77]
        self.client_zone = self.zone
        # failure injection
        self.client_position_offset = [0.0, 0.0, 0.0]
        self.drop_client_position_updates = False
        self.health_event_before_server = False
        self.unhandled: list[str] = []
        self.lag = 0.05
        self.agents: list["SimAgent"] = []

    # ---- helpers
    def later(self, fn: Callable[[], None], delay: float | None = None) -> None:
        t = threading.Timer(self.lag if delay is None else delay, fn)
        t.daemon = True
        t.start()

    def client_event(self, name: str, args: dict[str, Any] | None = None) -> None:
        payload = {"event": name, **(args or {})}
        for agent in list(self.agents):
            agent.on_event(name, payload)

    def wire(self, direction: str, name: str, **data: Any) -> None:
        if self.hub.wiretap["enabled"]:
            self.hub.append("wire", f"{direction}:{name}", self.guid, data)

    def player_json(self) -> dict[str, Any]:
        return {"socket": 1, "character_guid": str(self.guid), "entity_id": str(self.guid & GUID_MASK), "name": self.name,
                "status": self.status, "net": "Connected", "zone_id": self.zone, "shard_instance": "1",
                "endpoint": "127.0.0.1:5000", "position": self.vec(self.position)}

    @staticmethod
    def vec(v: list[float]) -> dict[str, float]:
        return {"x": v[0], "y": v[1], "z": v[2]}

    def snapshot(self, include: list[str] | None) -> dict[str, Any]:
        def wants(s: str) -> bool:
            return not include or s in include or "all" in include
        o: dict[str, Any] = {"socket_id": 1, "player_id": "77", "character_guid": str(self.guid),
                             "entity_id": str(self.guid & GUID_MASK), "status": self.status, "net_status": "Connected",
                             "zone_id": self.zone, "shard_instance": "1", "shard_time": time.time(), "name": self.name,
                             "position": self.vec(self.position), "orientation": {"x": 0, "y": 0, "z": 0, "w": 1},
                             "vitals": {"alive": self.alive, "state": "Living" if self.alive else "Dead",
                                        "health": self.health, "max_health": self.max_health, "shields": 0},
                             "progression": {"battleframe_sdb_id": 76164, "selected_loadout": 1, "level": self.level,
                                             "xp": 0, "elite_rank": 0, "elite_xp": 0}}
        if wants("missions"):
            o["missions"] = {"active_mission_id": self.active_mission, "completed": self.completed, "states": None}
        if wants("inventory"):
            o["inventory"] = {"Items": [{"SdbId": int(k), "Quantity": v} for k, v in self.inventory.items()]}
        return o

    # ---- admin fixtures (server authoritative change, then network to the client)
    def admin(self, command: str) -> str | None:
        parts = command.split()
        name, args = parts[0].lower(), parts[1:]
        if name in ("tp", "teleport"):
            self.position = [float(a) for a in args[:3]]
            self.wire("s2c", "ForcedMovement", fields={"Type": 1})

            def arrive() -> None:
                if not self.drop_client_position_updates:
                    self.client_position = list(self.position)
            self.later(arrive, 0.15)
        elif name == "hurtme":
            amount = int(args[0]) if args else 100
            self.apply_health(-amount, "EntityDamagedEvent")
        elif name == "healme":
            amount = int(args[0]) if args else 100
            self.apply_health(amount, "EntityHealedEvent")
        elif name in ("killme", "die", "suicide"):
            self.health, self.alive = 0, False
            self.hub.append("server", "bus:CharacterDiedEvent", self.guid, {"Character": self.name})
            self.wire("s2c", "CharacterDied")

            def died() -> None:
                self.client_alive, self.client_health = False, 0
                self.client_event("ON_DEATH", {"killer": None})
            self.later(died)
        elif name in ("respawn", "force_respawn"):
            self.health, self.alive = self.max_health, True
            self.hub.append("server", "bus:PlayerRespawnedEvent", self.guid, {"Character": self.name})

            def spawned() -> None:
                self.client_alive, self.client_health = True, self.health
                self.client_event("ON_SPAWN")
            self.later(spawned, 0.2)
        elif name in ("createitem", "giveitem"):
            item = args[0]
            self.inventory[item] = self.inventory.get(item, 0) + 1

            def granted() -> None:
                self.client_inventory = dict(self.inventory)
                self.client_event("ON_INVENTORY_CHANGED", {"sdb_id": int(item)})
            self.later(granted)
        elif name == "help":
            return None
        else:
            return None
        return None

    def apply_health(self, delta: int, bus: str) -> None:
        self.health = max(0, min(self.max_health, self.health + delta))
        target = self.health
        if self.health_event_before_server:
            # Broken causality: the client hears about it well before the server records the damage.
            self.client_health = target
            self.client_event("ON_HEALTH_CHANGED", {"health": target})
            self.later(lambda: self.hub.append("server", "bus:" + bus, self.guid, {"Amount": abs(delta)}), 1.0)
            return
        self.hub.append("server", "bus:" + bus, self.guid, {"Amount": abs(delta)})
        self.wire("s2c", "CharacterVitalsUpdate")
        if True:
            def update() -> None:
                self.client_health = target
                self.client_event("ON_HEALTH_CHANGED", {"health": target})
            self.later(update)

    def client_chat(self, text: str) -> None:
        self.wire("c2s", "Matrix.ChatMessage", len=len(text))
        self.hub.append("server", "server:chat", self.guid, {"text": text})
        self.later(lambda: self.client_event("ON_CHAT_MESSAGE", {"author": self.name, "text": text}))

    def gameplay_traffic(self) -> None:
        self.wire("c2s", "BaseController.MovementInput", handled=True, typecode="BaseController", msg="MovementInput")
        self.wire("c2s", "BaseController.PlayerReady", handled=True, typecode="BaseController", msg="PlayerReady")
        for name in self.unhandled:
            self.wire("c2s", name, handled=False)
        self.wire("s2c", "ObserverView.Keyframe")


# ------------------------------------------------------------------------------------------------ hub
class Command:
    def __init__(self, cid: str, op: str, args: dict[str, Any], target: str, timeout_s: float):
        self.id, self.op, self.args, self.target = cid, op, args, target or "*"
        self.created = time.time()
        self.expires = self.created + timeout_s
        self.delivered: float | None = None
        self.completed: float | None = None
        self.agent: str | None = None
        self.ok: bool | None = None
        self.value: Any = None
        self.error: str | None = None
        self.client_ms: float | None = None

    @property
    def state(self) -> str:
        return "completed" if self.completed else "delivered" if self.delivered else "queued"

    def to_json(self, include_args: bool = True) -> dict[str, Any]:
        o = {"id": self.id, "op": self.op, "target": self.target, "state": self.state, "agent": self.agent,
             "success": self.ok, "error": self.error, "value": self.value, "client_ms": self.client_ms}
        if self.delivered and self.completed:
            o["roundtrip_ms"] = round((self.completed - self.created) * 1000, 1)
        if include_args:
            o["args"] = self.args
        return o


class FakeHub:
    def __init__(self, token: str = "test-token", capacity: int = 100_000):
        self.token = token
        self.lock = threading.Condition()
        self.entries: deque[dict[str, Any]] = deque(maxlen=capacity)
        self.next_seq = 1
        self.started = time.monotonic()
        self.commands: dict[str, Command] = {}
        self.queue: list[Command] = []
        self.next_cmd = 0
        self.agents: dict[str, dict[str, Any]] = {}
        self.wiretap = {"enabled": True, "detail": 1, "exclude": ["Movement"], "include": [], "dropped_by_filter": 0}
        self.world = FakeWorld(self)
        self.requests: list[str] = []
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), self._handler())
        self.server.daemon_threads = True
        self.port = self.server.server_address[1]
        self.url = f"http://127.0.0.1:{self.port}/testdrive/v1"
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.append("hub", "hub:started", 0, {"port": self.port})

    def start(self) -> "FakeHub":
        self.thread.start()
        return self

    def stop(self) -> None:
        for agent in list(self.world.agents):
            agent.stop()
        self.server.shutdown()
        self.server.server_close()

    def __enter__(self) -> "FakeHub":
        return self.start()

    def __exit__(self, *exc) -> None:
        self.stop()

    # ---- timeline
    def mono(self) -> float:
        return (time.monotonic() - self.started) * 1000

    def append(self, src: str, kind: str, char: Any, data: Any) -> dict[str, Any]:
        with self.lock:
            e = {"seq": self.next_seq, "t": int(time.time() * 1000), "mono": round(self.mono(), 3), "src": src,
                 "kind": kind}
            if masked(char):
                e["char"] = str(masked(char))
            if data is not None:
                e["data"] = data
            self.entries.append(e)
            self.next_seq += 1
            self.lock.notify_all()
            return e

    def read(self, since: int, limit: int, src: list[str] | None, kinds: list[str] | None, char: int,
             wait_ms: int) -> tuple[list[dict[str, Any]], int, bool]:
        deadline = time.monotonic() + wait_ms / 1000
        cursor = since
        with self.lock:
            while True:
                first = self.entries[0]["seq"] if self.entries else self.next_seq
                truncated = since + 1 < first
                out, last = [], cursor
                for e in self.entries:
                    if e["seq"] <= cursor:
                        continue
                    last = e["seq"]
                    if src and e["src"] not in src:
                        continue
                    if char and e.get("char") and int(e["char"]) != char:
                        continue
                    if kinds and not any(e["kind"].startswith(k) for k in kinds):
                        continue
                    out.append(e)
                    if len(out) >= limit:
                        break
                if out:
                    return out, (out[-1]["seq"] if len(out) >= limit else last), truncated
                cursor = last
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    return [], cursor, truncated
                self.lock.wait(remaining)

    # ---- commands
    def _expire(self) -> None:
        now = time.time()
        for cmd in list(self.queue):
            if cmd.completed is None and now > cmd.expires:
                cmd.ok = False
                cmd.error = "timeout: no agent picked the command up" if cmd.delivered is None else "timeout: agent did not report a result"
                cmd.completed = now
                self.queue.remove(cmd)

    @staticmethod
    def matches(selector: str, agent: dict[str, Any]) -> bool:
        if not selector or selector == "*":
            return True
        kind, _, value = selector.partition(":")
        if not value:
            kind, value = "", selector
        if kind == "agent":
            return agent["id"] == value
        if kind == "char":
            return masked(value) != 0 and masked(value) == masked(agent.get("char_guid"))
        if kind == "name":
            return (agent.get("char_name") or "").lower() == value.lower()
        if kind == "ui":
            return (agent.get("uiset") or "").lower() == value.lower()
        if value.isdigit():
            return masked(value) == masked(agent.get("char_guid"))
        return agent["id"] == value or (agent.get("char_name") or "").lower() == value.lower()

    def enqueue(self, op: str, args: dict[str, Any], target: str, timeout_s: float) -> Command:
        with self.lock:
            self._expire()
            self.next_cmd += 1
            cmd = Command(f"c{self.next_cmd}", op, args, target, timeout_s)
            self.queue.append(cmd)
            self.commands[cmd.id] = cmd
            # Like the C# hub: the queued entry is written before any agent can take the command.
            self.append("hub", "cmd:queued", 0, {"id": cmd.id, "op": cmd.op, "target": cmd.target, "args": cmd.args})
            self.lock.notify_all()
        threading.Timer(timeout_s + 0.01, self._expire_locked).start()
        return cmd

    def _expire_locked(self) -> None:
        with self.lock:
            self._expire()
            self.lock.notify_all()

    def wait_command(self, cmd: Command, wait_ms: int) -> None:
        deadline = time.monotonic() + wait_ms / 1000
        with self.lock:
            while cmd.completed is None:
                self._expire()
                remaining = deadline - time.monotonic()
                if remaining <= 0 or cmd.completed is not None:
                    break
                self.lock.wait(min(remaining, 0.05))

    def take(self, agent: dict[str, Any], max_n: int, wait_ms: int) -> list[Command]:
        deadline = time.monotonic() + wait_ms / 1000
        with self.lock:
            while True:
                self._expire()
                taken = []
                for cmd in self.queue:
                    if cmd.delivered is None and self.matches(cmd.target, agent):
                        cmd.delivered = time.time()
                        cmd.agent = agent["id"]
                        taken.append(cmd)
                        if len(taken) >= max_n:
                            break
                if taken:
                    return taken
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    return []
                self.lock.wait(min(remaining, 0.05))

    def complete(self, agent_id: str, cid: str, ok: bool, value: Any, error: str | None, dur: Any) -> Command | None:
        with self.lock:
            cmd = self.commands.get(cid)
            if cmd is None or cmd.completed is not None:
                return None
            cmd.agent = cmd.agent or agent_id
            cmd.ok, cmd.value, cmd.error, cmd.client_ms = ok, value, error, dur
            cmd.completed = time.time()
            if cmd in self.queue:
                self.queue.remove(cmd)
            self.lock.notify_all()
            return cmd

    def live_agents(self) -> list[dict[str, Any]]:
        now = time.time()
        return [dict(a, idle_ms=round((now - a["last"]) * 1000)) for a in sorted(self.agents.values(), key=lambda a: -a["last"])
                if now - a["last"] < 10]

    # ---- http
    def _handler(self):
        hub = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def log_message(self, *args: Any) -> None:  # silence
                pass

            def _send(self, status: int, payload: dict[str, Any]) -> None:
                body = json.dumps(payload).encode("utf-8")
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def do_GET(self) -> None:
                self._route("GET")

            def do_POST(self) -> None:
                self._route("POST")

            def _route(self, method: str) -> None:
                parsed = urllib.parse.urlparse(self.path)
                query = {k: v[-1] for k, v in urllib.parse.parse_qs(parsed.query).items()}
                length = int(self.headers.get("Content-Length") or 0)
                raw = self.rfile.read(length) if length else b""
                hub.requests.append(f"{method} {parsed.path}")
                try:
                    status, payload = hub.handle(method, parsed.path, query, self.headers, raw)
                except Exception as exc:  # noqa: BLE001
                    status, payload = 500, {"ok": False, "error": f"{type(exc).__name__}: {exc}"}
                self._send(status, payload)

        return Handler

    def handle(self, method: str, path: str, query: dict[str, str], headers: Any, raw: bytes) -> tuple[int, dict[str, Any]]:
        prefix = "/testdrive/v1"
        path = path.rstrip("/")
        ok = lambda o: (200, {**o, "ok": True})  # noqa: E731
        err = lambda s, m: (s, {"ok": False, "error": m})  # noqa: E731
        if path in ("", "/testdrive", prefix, prefix + "/ping"):
            return ok({"service": "pin-testdrive", "version": "1.0"})
        if not path.startswith(prefix + "/"):
            return err(404, "unknown path")
        supplied = headers.get("X-TestDrive-Token") or query.get("token") or ""
        if supplied != self.token:
            return err(401, "missing or bad token")
        seg = [s for s in path[len(prefix) + 1:].split("/") if s]
        body = json.loads(raw.decode("utf-8")) if raw.strip() else {}
        w = self.world
        if seg[0] == "status":
            with self.lock:
                last = self.next_seq - 1
                first = self.entries[0]["seq"] if self.entries else 1
            return ok({"service": "pin-testdrive", "version": "1.0", "started": "2026-10-03T00:00:00Z",
                       "server_time": int(time.time() * 1000), "mono": self.mono(), "timeline_seq": last,
                       "timeline_first": first, "port": self.port, "wiretap": self.wiretap,
                       "shards": [{"zone_id": w.zone, "instance": "1", "clients": 1}],
                       "players": [w.player_json()] if w.status else [], "agents": self.live_agents(),
                       "pending_client_commands": len(self.queue)})
        if seg[0] == "agents":
            return ok({"agents": self.live_agents()})
        if seg[0] == "players" and len(seg) == 1:
            return ok({"players": [w.player_json()]})
        if seg[0] == "players" and len(seg) >= 3:
            selector, action = urllib.parse.unquote(seg[1]), seg[2]
            if selector not in ("*", w.name, f"name:{w.name}") and masked(selector.split(":")[-1]) != masked(w.guid):
                return err(404, f"no connected character matches '{selector}'")
            if action == "snapshot":
                include = query.get("include", "").split(",") if query.get("include") else None
                snap = w.snapshot(include)
                snap.update({"synchronized": True, "seq": self.next_seq - 1, "mono": self.mono()})
                return ok(snap)
            if action == "inspect":
                return ok({"root": query.get("root", "player"), "path": query.get("path"), "synchronized": True,
                           "value": {"Name": w.name}})
            if action == "admin":
                commands = body.get("commands") or ([body["command"]] if body.get("command") else [])
                if not commands:
                    return err(400, "body needs 'command' or 'commands'")
                results = []
                for command in commands:
                    entry = self.append("fixture", "fixture:admin", w.guid, {"command": command})
                    error = w.admin(command)
                    results.append({"command": command, "ok": error is None, "error": error, "seq": entry["seq"],
                                    "synchronized": True})
                return ok({"results": results})
            if action == "console":
                entry = self.append("fixture", "fixture:client_console", w.guid, {"command": body.get("command")})
                return ok({"seq": entry["seq"]})
            if action == "wake":
                return ok({})
            return err(404, "unknown player action")
        if seg[:2] == ["client", "commands"]:
            wait_ms = int(query.get("wait_ms") or body.get("wait_ms") or 0)
            if method == "GET" and len(seg) == 2:
                with self.lock:
                    self._expire()
                    return ok({"pending": [c.to_json(False) for c in self.queue]})
            if len(seg) == 2:
                if not body.get("op"):
                    return err(400, "body needs 'op'")
                target = body.get("target") or "*"
                timeout_s = max(0.1, min(3600.0, float(body.get("timeout_ms", 30000)) / 1000))
                cmd = self.enqueue(body["op"], body.get("args") or {}, target, timeout_s)
            else:
                cmd = self.commands.get(seg[2])
                if cmd is None:
                    return err(404, "unknown or expired command id")
            if wait_ms > 0 and cmd.completed is None:
                self.wait_command(cmd, wait_ms)
            return ok(cmd.to_json())
        if seg[0] == "timeline" and len(seg) == 1:
            since = int(query.get("since") or 0)
            limit = max(1, min(20000, int(query.get("limit") or 1000)))
            wait_ms = max(0, min(120000, int(query.get("wait_ms") or 0)))
            src = query["src"].split(",") if query.get("src") else None
            kinds = query["kind"].split(",") if query.get("kind") else None
            entries, nxt, truncated = self.read(since, limit, src, kinds, masked(query.get("char") or 0), wait_ms)
            with self.lock:
                first = self.entries[0]["seq"] if self.entries else 1
            return ok({"entries": entries, "next": nxt, "truncated": truncated, "first_available": first})
        if seg == ["timeline", "mark"]:
            e = self.append("mark", "mark:" + str(body.get("label") or "mark"), masked(body.get("char") or 0),
                            body.get("data"))
            return ok({"seq": e["seq"], "t": e["t"], "mono": e["mono"]})
        if seg[0] == "wiretap":
            if method == "POST":
                for key in ("enabled", "detail", "include", "exclude"):
                    if key in body:
                        self.wiretap[key] = body[key]
            return ok(dict(self.wiretap))
        if seg[:2] == ["admin", "commands"]:
            return ok({"text": "Available Commands:\ntp: Teleport your character\n"})
        if seg[:2] == ["agent", "sync"]:
            return self.agent_sync(body, query)
        return err(404, "unknown route")

    def agent_sync(self, body: dict[str, Any], query: dict[str, str]) -> tuple[int, dict[str, Any]]:
        info = body.get("agent") or {}
        agent_id = info.get("id") or query.get("agent")
        if not agent_id:
            return 400, {"ok": False, "error": "agent.id missing"}
        with self.lock:
            agent = self.agents.get(agent_id)
            is_new = agent is None
            if is_new:
                agent = {"id": agent_id, "uiset": "?", "char_guid": None, "char_name": None, "syncs": 0}
                self.agents[agent_id] = agent
            agent["last"] = time.time()
            agent["syncs"] += 1
            agent["uiset"] = info.get("uiset") or agent["uiset"]
            if masked(info.get("char_guid")):
                agent["char_guid"] = str(info.get("char_guid"))
            agent["char_name"] = info.get("char_name") or agent["char_name"]
            agent["info"] = info
            if isinstance(info.get("client_ms"), (int, float)):
                agent["clock_offset_ms"] = self.mono() - info["client_ms"]
        if is_new:
            self.append("hub", "hub:agent_connected", masked(agent.get("char_guid")), {"id": agent_id, "uiset": agent["uiset"]})
        offset = agent.get("clock_offset_ms")
        char = masked(agent.get("char_guid"))
        for r in _as_list(body.get("results")):
            cmd = self.complete(agent_id, r.get("id"), bool(r.get("ok")), r.get("value"), r.get("error"), r.get("dur"))
            data = {"id": r.get("id"), "op": cmd.op if cmd else r.get("op"), "success": bool(r.get("ok")),
                    "error": r.get("error"), "value": r.get("value"), "client_t": r.get("t"), "dur_ms": r.get("dur"),
                    "agent": agent_id}
            if offset is not None and isinstance(r.get("t"), (int, float)):
                data["mono_est"] = round(r["t"] + offset, 1)
            self.append("client", "result:" + str(data["op"]), char, data)
        for e in _as_list(body.get("events")):
            data = {"args": e.get("args"), "client_t": e.get("t"), "n": e.get("n"), "agent": agent_id,
                    "uiset": agent["uiset"]}
            if offset is not None and isinstance(e.get("t"), (int, float)):
                data["mono_est"] = round(e["t"] + offset, 1)
            self.append("client", "event:" + str(e.get("name")), char, data)
        for line in _as_list(body.get("logs")):
            self.append("client", "log", char, {"text": line, "agent": agent_id})
        wait_ms = max(0, min(25000, int(body.get("wait_ms") or 0)))
        max_n = max(1, min(200, int(body.get("max") or 20)))
        commands = self.take(agent, max_n, wait_ms)
        for cmd in commands:
            self.append("hub", "cmd:delivered", char, {"id": cmd.id, "op": cmd.op, "agent": agent_id})
        return 200, {"ok": True, "server_time": int(time.time() * 1000), "mono": self.mono(), "seq": self.next_seq - 1,
                     "commands": [{"id": c.id, "op": c.op, "args": c.args} for c in commands]}


def _as_list(value: Any) -> list[Any]:
    if value is None:
        return []
    if isinstance(value, list):
        return value
    if isinstance(value, dict):
        if not value:
            return []
        if all(str(k).isdigit() for k in value):
            return [value[k] for k in sorted(value, key=int)]
    return [value]


# ------------------------------------------------------------------------------------------------ simulated agent
class SimAgent:
    """Python stand-in for lib_PINTestDrive.lua in MainUI, reading the client view of a FakeWorld."""

    def __init__(self, hub: FakeHub, uiset: str = "MainUI", session: str = "1700000000-123456"):
        self.hub = hub
        self.world = hub.world
        self.uiset = uiset
        self.session = session
        self.id = f"{session}-{uiset}"
        self.results: list[dict[str, Any]] = []
        self.events: list[dict[str, Any]] = []
        self.lock = threading.Lock()
        self.stop_flag = threading.Event()
        self.syncs = 0
        self.mode = "all"
        self.only: set[str] = set()
        self.off: set[str] = set()
        self.t0 = time.monotonic()
        self.loaded = 0.0
        self.thread = threading.Thread(target=self.loop, daemon=True)
        self.world.agents.append(self)

    def now(self) -> float:
        return round((time.monotonic() - self.t0) * 1000, 1)

    def start(self) -> "SimAgent":
        self.thread.start()
        return self

    def stop(self) -> None:
        self.stop_flag.set()

    def on_event(self, name: str, args: dict[str, Any]) -> None:
        if name in self.off or (self.mode == "only" and name not in self.only):
            return
        with self.lock:
            self.events.append({"name": name, "args": args, "t": self.now(), "n": 1})

    # -- the sync loop
    def loop(self) -> None:
        while not self.stop_flag.is_set():
            with self.lock:
                results, self.results = self.results, []
                events, self.events = self.events, []
            info = {"id": self.id, "uiset": self.uiset, "version": "1.0", "client_ms": self.now(), "syncs": self.syncs}
            if self.uiset == "MainUI":
                info.update({"char_guid": str(self.world.client_guid), "char_name": self.world.name, "ready": True})
            body = {"agent": info, "results": results, "events": events, "logs": [],
                    "wait_ms": 0 if results or events else 300, "max": 20}
            req = urllib.request.Request(f"{self.hub.url}/agent/sync?token={self.hub.token}&agent={self.id}",
                                         data=json.dumps(body).encode(), method="POST",
                                         headers={"Content-Type": "application/json"})
            try:
                with urllib.request.urlopen(req, timeout=10) as resp:
                    payload = json.loads(resp.read())
            except OSError:
                time.sleep(0.1)
                continue
            self.syncs += 1
            for cmd in payload.get("commands", []):
                self.execute(cmd)

    def finish(self, cid: str, ok: bool, value: Any = None, error: str | None = None, t0: float | None = None) -> None:
        t = self.now()
        entry = {"id": cid, "ok": ok, "t": t, "dur": t - (t0 if t0 is not None else t)}
        if ok:
            entry["value"] = value
        else:
            entry["error"] = error
        with self.lock:
            self.results.append(entry)

    def execute(self, cmd: dict[str, Any]) -> None:
        op, args, cid, t0 = cmd["op"], cmd.get("args") or {}, cmd["id"], self.now()
        w = self.world
        try:
            if op == "ping":
                self.finish(cid, True, {"pong": True, "client_ms": t0, "uiset": self.uiset, "echo": args.get("echo")}, t0=t0)
            elif op == "info":
                self.finish(cid, True, {"version": "1.0", "uiset": self.uiset, "agent": self.id, "has_pcall": True,
                                        "has_loadstring": False, "syncs": self.syncs, "degraded": False,
                                        "loaded_ms": self.loaded}, t0=t0)
            elif op == "call":
                ok, value = self.call(args.get("fn"), args.get("args") or [])
                self.finish(cid, ok, value if ok else None, None if ok else value, t0)
            elif op == "calls":
                out = []
                for c in _as_list(args.get("calls")):
                    ok, value = self.call(c.get("fn"), c.get("args") or [])
                    out.append({"ok": True, "value": value} if ok else {"ok": False, "error": value})
                self.finish(cid, True, out, t0=t0)
            elif op == "snapshot":
                sections = args.get("sections") or ["identity", "position", "vitals", "zone"]
                snap = {"client_ms": t0, "uiset": self.uiset}
                for s in sections:
                    if s == "identity":
                        snap[s] = {"info": w.name, "character_id": str(w.client_guid)}
                    elif s == "position":
                        snap[s] = {"position": self.client_pos()}
                    elif s == "vitals":
                        snap[s] = {"life": {"Health": w.client_health, "MaxHealth": w.max_health}}
                    elif s == "missions":
                        snap[s] = {"ids": ["<{entity}>"] * len(w.client_missions),
                                   "missions": [{"missionId": m, "name": f"Mission {m}"} for m in w.client_missions]}
                    elif s == "zone":
                        snap[s] = {"zone_id": w.zone}
                    else:
                        snap[s] = {"__error": "unknown section"}
                self.finish(cid, True, snap, t0=t0)
            elif op == "chat":
                w.client_chat(str(args.get("text")))
                self.finish(cid, True, True, t0=t0)
            elif op == "subscribe":
                mode, names = args.get("mode", "add"), _as_list(args.get("events"))
                if mode == "all":
                    self.mode, self.only = "all", set()
                elif mode == "only":
                    self.mode, self.only = "only", set(names)
                elif mode == "remove":
                    self.off |= set(names)
                else:
                    self.off -= set(names)
                self.finish(cid, True, {"mode": self.mode}, t0=t0)
            elif op == "sleep":
                seconds = float(args.get("seconds") or 0)
                threading.Timer(seconds, lambda: self.finish(cid, True, {"slept": seconds}, t0=t0)).start()
            elif op == "eval":
                self.finish(cid, False, error="loadstring is not available in this client sandbox", t0=t0)
            elif op == "reload_ui":
                self.finish(cid, True, True, t0=t0)

                def reload() -> None:
                    self.syncs = 0
                    self.loaded = self.now()
                    self.mode, self.only, self.off = "all", set(), set()
                threading.Timer(0.3, reload).start()
            elif op == "wait_event":
                self.finish(cid, False, error="not simulated", t0=t0)
            else:
                self.finish(cid, False, error=f"unknown op '{op}'", t0=t0)
        except Exception as exc:  # noqa: BLE001
            self.finish(cid, False, error=f"lua error: {exc}", t0=t0)

    def client_pos(self) -> dict[str, Any]:
        p = [a + b for a, b in zip(self.world.client_position, self.world.client_position_offset)]
        return {"x": p[0], "y": p[1], "z": p[2], "__ud": "userdata: 0x1"}

    def call(self, fn: Any, args: list[Any]) -> tuple[bool, Any]:
        w = self.world
        if not isinstance(fn, str):
            return False, "fn must be a string like 'Player.GetInfo'"
        root = fn.split(".")[0]
        if root not in ("Player", "Game", "System", "Chat", "Component"):
            return False, f"namespace not allowed: {root}"
        table: dict[str, Callable[[], Any]] = {
            "Player.GetCharacterId": lambda: str(w.client_guid),
            "Player.GetInfo": lambda: w.name,
            "Player.GetPosition": self.client_pos,
            "Player.IsReady": lambda: True,
            "Player.GetLevel": lambda: w.level,
            "Player.GetEliteLevelsInfo_Init": lambda: {"levels_per_rare": 10, "award_frame_min_level": 40,
                                                      "revert_cost": 50, "reroll_cost": 10},
            "Player.GetEliteLevelsInfo_All": lambda: {"current_level": 0, "current_xp": 0},
            "Player.GetEliteLevelsInfo_XpAndLevel": lambda: {"current_level": 0, "current_xp": 0},
            "Player.GetCurrentArchtype": lambda: "assault",
            "Player.GetCurrentLoadoutId": lambda: 1,
            "Player.GetLifeInfo": lambda: {"Health": w.client_health, "MaxHealth": w.max_health, "alive": w.client_alive},
            "Player.GetMissionIds": lambda: list(w.client_missions),
            "Player.GetInventory": lambda: [{"sdb_id": int(k), "quantity": v} for k, v in w.client_inventory.items()],
            "Game.GetZoneId": lambda: w.client_zone,
            "System.GetLocale": lambda: "en",
        }
        if fn not in table:
            member = fn.split(".")[-1]
            return False, f"unknown member {member} in {fn}"
        return True, [table[fn]()]

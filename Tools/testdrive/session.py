"""The context a scenario runs in: one client agent and one server-side character, driven in tandem.

A scenario receives a :class:`Tandem`. Client calls go through the hub to the in-client Lua agent; server
reads and admin fixtures run on the character's shard thread; the shared timeline shows both sides in one
order, so a scenario can assert what happened, on which side, and in which order.
"""
from __future__ import annotations

import math
import time
from dataclasses import dataclass, field
from typing import Any, Callable

from .hub import ClientCommandError, Hub, HubError
from .timeline import Entry, Match, Tail, TimelineTimeout, dig, mask_guid


class ScenarioFailed(AssertionError):
    """A hard requirement of the scenario did not hold."""


class ScenarioSkipped(Exception):
    """The scenario does not apply to this session (missing parameter, unsupported client API...)."""


class ScenarioBlocked(Exception):
    """A prerequisite (hub, agent, character in world) is not available."""


@dataclass
class Check:
    name: str
    ok: bool
    detail: str = ""
    evidence: dict[str, Any] = field(default_factory=dict)
    seq: int | None = None
    kind: str = "check"           # check | agree | require | order

    def to_json(self) -> dict[str, Any]:
        return {"name": self.name, "ok": self.ok, "detail": self.detail, "evidence": self.evidence,
                "seq": self.seq, "kind": self.kind}


# ---------------------------------------------------------------------------------------------- values
def vec3(value: Any) -> tuple[float, float, float] | None:
    """Reads a position from either side: {x,y,z} / {X,Y,Z} / [x,y,z] / Lua-array dict / {"1":x,...}."""
    if value is None:
        return None
    if isinstance(value, dict):
        if "__error" in value:
            return None
        keys = {str(k).lower(): v for k, v in value.items()}
        if all(k in keys for k in ("x", "y", "z")):
            try:
                return float(keys["x"]), float(keys["y"]), float(keys["z"])
            except (TypeError, ValueError):
                return None
        if all(k in keys for k in ("1", "2", "3")):
            return vec3([keys["1"], keys["2"], keys["3"]])
        for nested in ("position", "pos", "value"):
            if nested in keys:
                return vec3(keys[nested])
        return None
    if isinstance(value, (list, tuple)) and len(value) >= 3:
        try:
            return float(value[0]), float(value[1]), float(value[2])
        except (TypeError, ValueError):
            return vec3(value[0])
    if isinstance(value, (list, tuple)) and len(value) == 1:
        return vec3(value[0])
    return None


def distance(a: Any, b: Any) -> float | None:
    va, vb = vec3(a), vec3(b)
    if va is None or vb is None:
        return None
    return math.sqrt(sum((x - y) ** 2 for x, y in zip(va, vb)))


def number(value: Any, *keys: str) -> float | None:
    """First numeric value found under any of ``keys`` (case-insensitive, searched recursively), or the value itself."""
    if isinstance(value, bool):
        return None
    if isinstance(value, (int, float)):
        return float(value)
    if isinstance(value, str):
        try:
            return float(value)
        except ValueError:
            return None
    wanted = {k.lower() for k in keys}
    if isinstance(value, dict):
        for k, v in value.items():
            if str(k).lower() in wanted and isinstance(v, (int, float)) and not isinstance(v, bool):
                return float(v)
        for v in value.values():
            if isinstance(v, (dict, list)):
                found = number(v, *keys) if keys else None
                if found is not None:
                    return found
    if isinstance(value, list):
        for v in value:
            found = number(v, *keys) if keys else (number(v) if isinstance(v, (int, float)) else None)
            if found is not None:
                return found
    return None


def unavailable(value: Any) -> bool:
    """True when the agent reported that a client API could not be read (``{"__error": ...}``)."""
    return isinstance(value, dict) and "__error" in value


def first(value: Any) -> Any:
    """Client ``call`` returns the list of Lua return values; most functions return one."""
    if isinstance(value, list):
        return value[0] if value else None
    if isinstance(value, dict) and set(value.keys()) <= {"1", "2", "3", "4", "5"} and "1" in value:
        return value["1"]
    return value


# ---------------------------------------------------------------------------------------------- tandem
class Tandem:
    def __init__(self, hub: Hub, tail: Tail, client_target: str, player: str, params: dict[str, Any] | None = None,
                 deadline: float | None = None, log: Callable[[str], None] | None = None):
        self.hub = hub
        self.tail = tail
        self.client_target = client_target
        self.player = player
        self.params = dict(params or {})
        self.deadline = deadline
        self.checks: list[Check] = []
        self.notes: list[dict[str, Any]] = []
        self.client_ops: list[dict[str, Any]] = []
        self._log = log or (lambda _msg: None)
        self.character_guid: str | None = None
        self.character_name: str | None = None

    # ---------------------------------------------------------------- time budget
    def remaining(self, wanted: float) -> float:
        if self.deadline is None:
            return wanted
        left = self.deadline - time.monotonic()
        if left <= 0:
            raise ScenarioFailed("scenario time budget exhausted")
        return min(wanted, left)

    def sleep(self, seconds: float) -> None:
        time.sleep(self.remaining(seconds))

    def log(self, message: str) -> None:
        self._log(message)

    def param(self, name: str, default: Any = None) -> Any:
        return self.params.get(name, default)

    # ---------------------------------------------------------------- timeline
    def mark(self, label: str, **data: Any) -> int:
        entry = self.hub.mark(label, data or None, self.character_guid)
        return int(entry.get("seq", 0))

    def poll(self) -> list[Entry]:
        return self.tail.poll()

    def wait(self, kind: Any = None, src: Any = None, where: Any = None, timeout: float = 10.0,
             after: int | None = None, char: Any = "self") -> Entry:
        """Waits for a timeline entry. ``char='self'`` restricts to this session's character (entries with no
        character always match). Raises :class:`TimelineTimeout` (a failure) when nothing arrives."""
        match = Match(kind=kind, src=src, where=where, char=self.character_guid if char == "self" else char)
        return self.tail.wait_for(match, self.remaining(timeout), after)

    def wait_client_event(self, name: str, where: Any = None, timeout: float = 15.0, after: int | None = None) -> Entry:
        return self.wait("event:" + name, "client", where, timeout, after)

    def wait_server(self, kind: str, where: Any = None, timeout: float = 10.0, after: int | None = None) -> Entry:
        if ":" not in kind:
            kind = "bus:" + kind
        return self.wait(kind, "server", where, timeout, after)

    def wait_wire(self, kind: str, where: Any = None, timeout: float = 10.0, after: int | None = None) -> Entry:
        return self.wait(kind, "wire", where, timeout, after)

    def find(self, kind: Any = None, src: Any = None, where: Any = None, after: int | None = None,
             before: int | None = None, char: Any = "self") -> list[Entry]:
        self.tail.poll()
        match = Match(kind=kind, src=src, where=where, char=self.character_guid if char == "self" else char)
        return self.tail.find(match, after, before)

    # ---------------------------------------------------------------- client side
    def client_run(self, op: str, timeout: float = 30.0, **args: Any) -> dict[str, Any]:
        cmd = self.hub.run(op, args, self.client_target, self.remaining(timeout))
        self.client_ops.append({"op": op, "args": args, "success": cmd.get("success"), "error": cmd.get("error"),
                                "roundtrip_ms": cmd.get("roundtrip_ms"), "client_ms": cmd.get("client_ms")})
        return cmd

    def client(self, op: str, timeout: float = 30.0, **args: Any) -> Any:
        cmd = self.client_run(op, timeout, **args)
        if not cmd.get("success"):
            raise ClientCommandError(op, cmd.get("error"), cmd)
        return cmd.get("value")

    def call(self, fn: str, *args: Any, timeout: float = 30.0) -> list[Any]:
        """Calls a client Lua API function (e.g. ``Player.GetPosition``); returns all its return values."""
        value = self.client("call", timeout, fn=fn, args=list(args))
        if isinstance(value, dict):  # Lua array that came back as an object
            return [value[k] for k in sorted(value, key=lambda s: int(s) if str(s).isdigit() else 0)]
        return value if isinstance(value, list) else [value]

    def call1(self, fn: str, *args: Any, timeout: float = 30.0) -> Any:
        values = self.call(fn, *args, timeout=timeout)
        value = values[0] if values else None
        return None if value == "<nil>" else value

    def try_call1(self, fn: str, *args: Any) -> tuple[bool, Any]:
        try:
            return True, self.call1(fn, *args)
        except ClientCommandError as exc:
            return False, exc.error

    def calls(self, *calls: tuple[str, list[Any]] | str) -> list[dict[str, Any]]:
        spec = [{"fn": c, "args": []} if isinstance(c, str) else {"fn": c[0], "args": list(c[1])} for c in calls]
        value = self.client("calls", calls=spec)
        return value if isinstance(value, list) else [value[k] for k in sorted(value, key=int)]

    def client_snapshot(self, *sections: str) -> dict[str, Any]:
        args = {"sections": list(sections)} if sections else {}
        return self.client("snapshot", **args) or {}

    # ---------------------------------------------------------------- server side
    def server_snapshot(self, *include: str) -> dict[str, Any]:
        return self.hub.snapshot(self.player, list(include) if include else None)

    def inspect(self, path: str | None = None, root: str = "player", depth: int = 3) -> Any:
        return self.hub.inspect(self.player, root, path, depth).get("value")

    def admin(self, *commands: str, check: bool = True) -> list[dict[str, Any]]:
        results = self.hub.admin(self.player, *commands)
        if check:
            for r in results:
                if not r.get("ok"):
                    raise ScenarioFailed(f"admin fixture '{r.get('command')}' failed: {r.get('error')}")
        return results

    # ---------------------------------------------------------------- assertions
    def _record(self, check: Check) -> bool:
        check.seq = check.seq or self.tail.last_seq
        self.checks.append(check)
        self._log(("  ok   " if check.ok else "  FAIL ") + check.name + (f"  ({check.detail})" if check.detail else ""))
        return check.ok

    def check(self, ok: Any, name: str, detail: str = "", **evidence: Any) -> bool:
        """Soft assertion: recorded, the scenario continues; any failed check fails the scenario."""
        return self._record(Check(name, bool(ok), detail, evidence))

    def require(self, ok: Any, name: str, detail: str = "", **evidence: Any) -> None:
        """Hard assertion: stops the scenario when false."""
        if not self._record(Check(name, bool(ok), detail, evidence, kind="require")):
            raise ScenarioFailed(f"{name}: {detail}" if detail else name)

    def agree(self, name: str, client_value: Any, server_value: Any, tolerance: float | None = None,
              normalize: Callable[[Any], Any] | None = None) -> bool:
        """Tandem assertion: the client's view and the server's authoritative state must agree.
        Vectors compare by distance, numbers within ``tolerance``, everything else by equality."""
        cv = normalize(client_value) if normalize else client_value
        sv = normalize(server_value) if normalize else server_value
        detail = ""
        if cv is None or sv is None:
            ok = False
            detail = f"missing value (client={cv!r}, server={sv!r})"
        elif vec3(cv) is not None and vec3(sv) is not None and not isinstance(cv, (int, float)):
            d = distance(cv, sv)
            tol = 1.0 if tolerance is None else tolerance
            ok = d is not None and d <= tol
            detail = f"distance {d:.3f} (tolerance {tol})"
        elif isinstance(cv, int) and isinstance(sv, int) and not isinstance(cv, bool) and not tolerance:
            ok = cv == sv  # exact: 64-bit guids lose their low bits as floats
            detail = f"client {cv} vs server {sv}"
        elif isinstance(cv, (int, float)) and isinstance(sv, (int, float)) and not isinstance(cv, bool):
            tol = 0.0 if tolerance is None else tolerance
            ok = abs(float(cv) - float(sv)) <= tol
            detail = f"client {cv} vs server {sv} (tolerance {tol})"
        else:
            ok = cv == sv or str(cv) == str(sv)
            detail = f"client {cv!r} vs server {sv!r}"
        return self._record(Check(name, ok, detail, {"client": client_value, "server": server_value}, kind="agree"))

    def check_order(self, name: str, *entries: Entry | None) -> bool:
        """Causality: the given timeline entries exist and appear in this order."""
        present = [e for e in entries if e is not None]
        ok = len(present) == len(entries) and all(a.seq < b.seq for a, b in zip(present, present[1:]))
        detail = " -> ".join(f"{e.kind}#{e.seq}" if e else "<missing>" for e in entries)
        return self._record(Check(name, ok, detail, {"seqs": [e.seq if e else None for e in entries]}, kind="order"))

    progress_file = None  # set by the runner: partial results survive an interrupted run

    def progress(self, record: dict[str, Any]) -> None:
        if self.progress_file is None:
            return
        import json as _json
        with open(self.progress_file, "a", encoding="utf-8") as handle:
            handle.write(_json.dumps(record, ensure_ascii=False, default=str) + "\n")

    def note(self, text: str, **data: Any) -> None:
        self.notes.append({"text": text, "data": data, "seq": self.tail.last_seq})
        self._log("  note " + text)

    def skip(self, reason: str) -> None:
        raise ScenarioSkipped(reason)

    @property
    def failed(self) -> bool:
        return any(not c.ok for c in self.checks)


# ---------------------------------------------------------------------------------------------- connection
def find_world_session(hub: Hub, client_target: str | None = None, player: str = "*") -> tuple[str, str, str, str] | None:
    """Pairs a live MainUI agent with a playing server character (same masked guid).
    Returns (client_target, player_selector, character_guid, name) or None."""
    status = hub.status()
    players = [p for p in status.get("players", []) if p.get("character_guid") not in (None, "0")]
    agents = [a for a in status.get("agents", []) if (a.get("uiset") or "").lower() == "mainui"]
    for agent in agents:
        guid = mask_guid(agent.get("char_guid"))
        if guid is None:
            continue
        if client_target and client_target not in ("*", f"agent:{agent.get('id')}", f"ui:{agent.get('uiset')}") \
                and mask_guid(client_target.split(":", 1)[-1]) != guid:
            continue
        for p in players:
            if mask_guid(p.get("character_guid")) != guid:
                continue
            if player not in ("*", None) and player not in (p.get("name"), f"name:{p.get('name')}") \
                    and mask_guid(player.split(":", 1)[-1]) != guid:
                continue
            if p.get("status") != "Playing":
                continue
            # Target the character, not the agent id: a UI reload starts a new agent (new id) for the same character.
            return (f"char:{p.get('character_guid')}", str(p.get("character_guid")), str(p.get("character_guid")),
                    p.get("name") or agent.get("char_name") or "")
    return None


def wait_world_session(hub: Hub, timeout: float, client_target: str | None = None, player: str = "*",
                       on_wait: Callable[[dict[str, Any]], None] | None = None) -> tuple[str, str, str, str]:
    deadline = time.monotonic() + timeout
    last_status: dict[str, Any] = {}
    while True:
        try:
            found = find_world_session(hub, client_target, player)
            if found:
                return found
            last_status = hub.status()
            if on_wait:
                on_wait(last_status)
        except HubError as exc:
            last_status = {"error": str(exc)}
        if time.monotonic() > deadline:
            agents = [(a.get("uiset"), a.get("char_guid")) for a in last_status.get("agents", [])]
            players = [(p.get("name"), p.get("status")) for p in last_status.get("players", [])]
            raise ScenarioBlocked(f"no in-world client agent paired with a playing character after {timeout:.0f}s "
                                  f"(agents={agents}, players={players}, error={last_status.get('error')})")
        time.sleep(1.0)


def find_agent(hub: Hub, uiset: str | None = None) -> dict[str, Any] | None:
    for agent in hub.agents():
        if uiset is None or (agent.get("uiset") or "").lower() == uiset.lower():
            return agent
    return None


__all__ = [
    "Check", "ClientCommandError", "HubError", "ScenarioBlocked", "ScenarioFailed", "ScenarioSkipped", "Tandem",
    "TimelineTimeout", "dig", "distance", "find_agent", "find_world_session", "first", "mask_guid", "number",
    "unavailable", "vec3", "wait_world_session",
]

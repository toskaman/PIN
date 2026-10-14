"""HTTP client for the GameServer TestDrive hub (UdpHosts/GameServer/Systems/TestDrive/TestDriveHub.cs).

Standard library only. Every route except ``ping`` needs the token (sent as ``X-TestDrive-Token``).
"""
from __future__ import annotations

import json
import os
import socket
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import Any

DEFAULT_URL = "http://127.0.0.1:4499/testdrive/v1"
DISCOVERY_FILE = "pin_testdrive_hub.json"


class HubError(RuntimeError):
    """The hub answered with an error (or could not be reached)."""

    def __init__(self, message: str, status: int | None = None, body: Any = None):
        super().__init__(message)
        self.status = status
        self.body = body


class ClientCommandError(RuntimeError):
    """A command executed by the in-client agent reported a failure (or timed out)."""

    def __init__(self, op: str, error: str | None, command: dict[str, Any]):
        super().__init__(f"client op '{op}' failed: {error}")
        self.op = op
        self.error = error or ""
        self.command = command

    @property
    def timed_out(self) -> bool:
        return self.error.startswith("timeout")


def normalize_url(url: str) -> str:
    url = url.strip().rstrip("/")
    if not url.startswith(("http://", "https://")):
        url = "http://" + url
    if not url.endswith("/testdrive/v1"):
        url += "/testdrive/v1"
    return url


def discovery_path() -> Path:
    return Path(tempfile.gettempdir()) / DISCOVERY_FILE


def read_discovery(path: Path | None = None) -> dict[str, Any] | None:
    path = path or discovery_path()
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return None


class Hub:
    """Thin, synchronous wrapper around the TestDrive REST API."""

    def __init__(self, url: str = DEFAULT_URL, token: str = "", timeout: float = 30.0):
        self.url = normalize_url(url)
        self.token = token
        self.timeout = timeout
        self.requests = 0

    # ------------------------------------------------------------------ construction
    @classmethod
    def discover(cls, url: str | None = None, token: str | None = None, timeout: float = 30.0) -> "Hub":
        """Explicit arguments, then PIN_TESTDRIVE_URL/PIN_TESTDRIVE_TOKEN, then the hub's discovery file
        (%TEMP%/pin_testdrive_hub.json, written by the GameServer at start)."""
        url = url or os.environ.get("PIN_TESTDRIVE_URL")
        token = token if token is not None else os.environ.get("PIN_TESTDRIVE_TOKEN")
        if not url or token is None:
            found = read_discovery()
            if found:
                url = url or found.get("url")
                if token is None:
                    token = found.get("token")
        return cls(url or DEFAULT_URL, token or "", timeout)

    def __repr__(self) -> str:
        return f"Hub({self.url!r})"

    # ------------------------------------------------------------------ transport
    def request(self, method: str, path: str, query: dict[str, Any] | None = None, body: Any = None,
                timeout: float | None = None) -> dict[str, Any]:
        url = self.url + "/" + path.lstrip("/")
        if query:
            clean = {k: v for k, v in query.items() if v is not None}
            if clean:
                url += "?" + urllib.parse.urlencode(clean)
        data = None
        headers = {"X-TestDrive-Token": self.token, "Accept": "application/json"}
        if body is not None:
            data = json.dumps(body).encode("utf-8")
            headers["Content-Type"] = "application/json"
        req = urllib.request.Request(url, data=data, method=method, headers=headers)
        self.requests += 1
        try:
            with urllib.request.urlopen(req, timeout=timeout or self.timeout) as resp:
                text = resp.read().decode("utf-8", errors="replace")
                status = resp.status
        except urllib.error.HTTPError as exc:
            text = exc.read().decode("utf-8", errors="replace")
            status = exc.code
        except (urllib.error.URLError, socket.timeout, ConnectionError, OSError) as exc:
            reason = getattr(exc, "reason", exc)
            raise HubError(f"TestDrive hub unreachable at {self.url}: {reason}") from exc
        try:
            payload = json.loads(text) if text else {}
        except ValueError:
            raise HubError(f"{method} {path}: non-JSON answer (HTTP {status})", status, text) from None
        if status >= 400 or payload.get("ok") is False:
            raise HubError(f"{method} {path}: HTTP {status}: {payload.get('error', text[:200])}", status, payload)
        return payload

    def get(self, path: str, timeout: float | None = None, **query: Any) -> dict[str, Any]:
        return self.request("GET", path, query, timeout=timeout)

    def post(self, path: str, body: Any = None, timeout: float | None = None, **query: Any) -> dict[str, Any]:
        return self.request("POST", path, query, body if body is not None else {}, timeout=timeout)

    # ------------------------------------------------------------------ hub
    def ping(self) -> dict[str, Any]:
        return self.get("ping", timeout=5)

    def alive(self) -> bool:
        try:
            return self.ping().get("service") == "pin-testdrive"
        except HubError:
            return False

    def wait_alive(self, seconds: float, poll: float = 0.5, process=None) -> bool:
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            if process is not None and process.poll() is not None:
                return False
            if self.alive():
                return True
            time.sleep(poll)
        return False

    def status(self) -> dict[str, Any]:
        return self.get("status")

    def agents(self, stale: bool = False) -> list[dict[str, Any]]:
        return self.get("agents", stale="1" if stale else None).get("agents", [])

    def players(self) -> list[dict[str, Any]]:
        return self.get("players").get("players", [])

    def admin_command_list(self) -> str:
        return self.get("admin/commands").get("text") or ""

    # ------------------------------------------------------------------ server side
    def server_eval(self, code: str) -> dict[str, Any]:
        return self.post("server/eval", {"code": code}, timeout=30)

    def snapshot(self, player: str = "*", include: list[str] | tuple[str, ...] | None = None) -> dict[str, Any]:
        return self.get(f"players/{_sel(player)}/snapshot", include=",".join(include) if include else None)

    def inspect(self, player: str = "*", root: str = "player", path: str | None = None, depth: int = 3,
                max_items: int = 200) -> dict[str, Any]:
        return self.request("GET", f"players/{_sel(player)}/inspect",
                            {"root": root, "path": path, "depth": depth, "max_items": max_items})

    def admin(self, player: str, *commands: str) -> list[dict[str, Any]]:
        return self.post(f"players/{_sel(player)}/admin", {"commands": list(commands)}, timeout=max(self.timeout, 10 + 5 * len(commands))).get("results", [])

    def console(self, player: str, command: str) -> dict[str, Any]:
        return self.post(f"players/{_sel(player)}/console", {"command": command})

    def wake(self, player: str = "*") -> None:
        self.post(f"players/{_sel(player)}/wake")

    def catalog(self, table: str | None = None, offset: int = 0, limit: int = 100_000) -> dict[str, Any]:
        """Static DB tables (sizes) or the ids of one table / sweep kind (ability, item, vehicle, ...)."""
        return self.get("catalog" + (f"/{table}" if table else ""), offset=offset, limit=limit)

    def interactables(self, player: str = "*") -> list[dict[str, Any]]:
        """Interactable entities on the character's shard (terminals, garages, vendors, mission givers...)."""
        return self.get(f"players/{_sel(player)}/interactables").get("interactables", [])

    def interact(self, player: str, entity: Any) -> dict[str, Any]:
        """Begins an interaction server-side exactly like the Interact key (scripted client input is refused)."""
        return self.get(f"players/{_sel(player)}/interact", entity=str(entity))

    def nearby(self, player: str = "*", radius: float = 100, max_count: int = 100) -> list[dict[str, Any]]:
        return self.get(f"players/{_sel(player)}/nearby", radius=radius, max=max_count).get("entities", [])

    def sweep(self, player: str, kind: str, ids: list[int] | None = None, offset: int = 0, limit: int = 25,
              keep: bool = False, allow_hazards: bool = False) -> dict[str, Any]:
        """Exercises a batch of static DB ids of one kind on the character and undoes it (see TestDriveSweep.cs)."""
        body: dict[str, Any] = {"kind": kind, "keep": keep, "allow_hazards": allow_hazards}
        if ids is not None:
            body["ids"] = [str(i) for i in ids]
        else:
            body.update({"offset": offset, "limit": limit})
        return self.post(f"players/{_sel(player)}/sweep", body, timeout=max(self.timeout, 180))

    # ------------------------------------------------------------------ client side
    def enqueue(self, op: str, args: dict[str, Any] | None = None, target: str = "*", timeout_ms: int = 30_000,
                wait_ms: int = 0) -> dict[str, Any]:
        body = {"op": op, "args": args or {}, "target": target, "timeout_ms": timeout_ms, "wait_ms": wait_ms}
        return self.post("client/commands", body, timeout=self.timeout + wait_ms / 1000.0)

    def command(self, command_id: str, wait_ms: int = 0) -> dict[str, Any]:
        return self.get(f"client/commands/{command_id}", wait_ms=wait_ms or None, timeout=self.timeout + wait_ms / 1000.0)

    def pending(self) -> list[dict[str, Any]]:
        return self.get("client/commands").get("pending", [])

    def run(self, op: str, args: dict[str, Any] | None = None, target: str = "*", timeout: float = 30.0) -> dict[str, Any]:
        """Queues a client command and waits for its completion; returns the completed command record."""
        timeout_ms = int(max(0.1, timeout) * 1000)
        cmd = self.enqueue(op, args, target, timeout_ms=timeout_ms, wait_ms=min(timeout_ms, 20_000))
        deadline = time.monotonic() + timeout + 5
        while cmd.get("state") != "completed":
            if time.monotonic() > deadline:
                raise ClientCommandError(op, "timeout: orchestrator gave up waiting", cmd)
            cmd = self.command(cmd["id"], wait_ms=20_000)
        return cmd

    def call_client(self, op: str, args: dict[str, Any] | None = None, target: str = "*", timeout: float = 30.0) -> Any:
        """Like run() but returns the command's value and raises ClientCommandError on failure."""
        cmd = self.run(op, args, target, timeout)
        if not cmd.get("success"):
            raise ClientCommandError(op, cmd.get("error"), cmd)
        return cmd.get("value")

    # ------------------------------------------------------------------ timeline
    def timeline(self, since: int = 0, limit: int = 1000, src: str | None = None, kind: str | None = None,
                 char: str | int | None = None, wait_ms: int = 0) -> dict[str, Any]:
        return self.get("timeline", since=since, limit=limit, src=src, kind=kind, char=char,
                        wait_ms=wait_ms or None, timeout=self.timeout + wait_ms / 1000.0)

    def mark(self, label: str, data: Any = None, char: str | int | None = None) -> dict[str, Any]:
        body: dict[str, Any] = {"label": label}
        if data is not None:
            body["data"] = data
        if char:
            body["char"] = str(char)
        return self.post("timeline/mark", body)

    def wiretap(self, enabled: bool | None = None, detail: int | None = None, include: list[str] | None = None,
                exclude: list[str] | None = None) -> dict[str, Any]:
        if enabled is None and detail is None and include is None and exclude is None:
            return self.get("wiretap")
        body: dict[str, Any] = {}
        if enabled is not None:
            body["enabled"] = enabled
        if detail is not None:
            body["detail"] = detail
        if include is not None:
            body["include"] = include
        if exclude is not None:
            body["exclude"] = exclude
        return self.post("wiretap", body)


def _sel(selector: str) -> str:
    return urllib.parse.quote(str(selector or "*"), safe=":*")

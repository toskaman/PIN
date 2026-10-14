"""Runs the real client agent (client_testdrive/system/gui/lib/lib_PINTestDrive.lua) under lupa, with the
Firefall UI sandbox pieces it uses (callback scheduler, HTTP.IssueRequest, System/Player/Game stubs) bridged to
Python, so the orchestrator can drive the actual Lua agent through a hub over real HTTP.
"""
from __future__ import annotations

import heapq
import json
import queue
import threading
import time
import urllib.request
from pathlib import Path
from typing import Any

try:
    import lupa.lua51 as lupa_mod  # the client runs Lua 5.1
except ImportError:  # pragma: no cover
    try:
        import lupa as lupa_mod  # type: ignore
    except ImportError:
        lupa_mod = None

ROOT = Path(__file__).resolve().parents[2]
AGENT = ROOT / "client_testdrive" / "system" / "gui" / "lib" / "lib_PINTestDrive.lua"

STUBS = r"""
local world = ...
package.preload.network = function() return HTTP end
package.preload.unicode = function() unicode = string; return unicode end
Player = {}
function Player.GetCharacterId() return world.char_guid end
function Player.GetInfo() return world.name end
function Player.GetPosition() return {x = world.x, y = world.y, z = world.z} end
function Player.IsReady() return true end
function Player.GetLevel() return world.level end
function Player.GetLifeInfo() return {Health = world.health, MaxHealth = world.max_health} end
function Player.GetMissionIds() return {world.mission} end
-- 2026-10-03: what the HUD uses to act (ability slots, items, interactions, loadout ids as userdata)
local LOADOUT = newproxy and newproxy(true) or {}
if newproxy then getmetatable(LOADOUT).__tostring = function() return "<{entity}>" end end
world.activated = {}
function Player.GetAbilities() return {slotted = {["1"] = {abilityId = 1001, itemTypeId = 5001}, ["4"] = {abilityId = 1004, itemTypeId = 5004}}} end
function Player.GetWorldType() return "pve" end
function Player.GetLoadoutList() return {{name = "Loadout 25772", id = LOADOUT, item_guid = "99"}} end
function Player.EquipLoadout(id) if id ~= LOADOUT then error("bad id") end world.equipped = id end
function Player.ActivateTech(_, item) world.activated[#world.activated + 1] = item end
function Player.BeginInteraction(id) world.interacted = id end
function Player.EndInteraction() world.interacted = nil end
function Player.GetCurrentLoadoutId() return LOADOUT end
function isequal(a, b) return (a == LOADOUT and tostring(b) == "25772") or a == b end
function Player.GetCurrentArchtype() return "assault" end
Game = {}
function Game.GetZoneId() return world.zone end
function Game.GetSubzoneNameAt() return "Sunken Harbor" end
System = {}
local cvars = {}
function System.GetArg(name) return world.args[name] end
function System.GetClientTime() return world.clock() end
function System.GetCvar(k) return cvars[k] end
function System.SetCvar(k, v) cvars[k] = v end
function System.GetLocale() return "en" end
function System.GetBuildInfo() return {build = "prod-1962"} end
function System.IsDevMode() return false end
function System.GetProtocolVersion() return 1962 end
function System.ReloadUI() world.reloads = world.reloads + 1 end
Chat = {}
function Chat.SendChannelText(channel, text) world.chat(channel, text) end
Component = {}
function Component.GetInputMode() return "game" end
"""


def _to_py(value: Any, depth: int = 0) -> Any:
    if depth > 20:
        return None
    if lupa_mod is not None and lupa_mod.lua_type(value) == "table":
        keys = list(value.keys())
        if keys and all(isinstance(k, (int, float)) and int(k) == k for k in keys) and \
                sorted(int(k) for k in keys) == list(range(1, len(keys) + 1)):
            return [_to_py(value[i], depth + 1) for i in range(1, len(keys) + 1)]
        if not keys:
            return {}
        return {str(k): _to_py(value[k], depth + 1) for k in keys}
    return value


class LuaAgentHost:
    """One MainUI agent. All Lua runs on one thread (lupa runtimes are not thread-safe)."""

    def __init__(self, hub_url: str, token: str, world: dict[str, Any] | None = None, uiset: str = "MainUI"):
        if lupa_mod is None:
            raise RuntimeError("lupa is not installed")
        self.hub_url, self.token, self.uiset = hub_url, token, uiset
        self.world = {"char_guid": "81985529216486706", "name": "Tester", "x": 100.0, "y": 200.0, "z": 50.0,
                      "level": 30, "health": 1000, "max_health": 1000, "mission": 1234, "zone": 448, "reloads": 0,
                      **(world or {})}
        self.chat_log: list[tuple[str, str]] = []
        self.inbox: queue.Queue = queue.Queue()
        self.timers: list[tuple[float, int, Any, Any]] = []
        self.cancelled: set[int] = set()
        self.timer_id = 0
        self.t0 = time.monotonic()
        self.stop_flag = threading.Event()
        self.ready = threading.Event()
        self.error: BaseException | None = None
        self.thread = threading.Thread(target=self._run, daemon=True)

    def clock(self) -> float:
        return (time.monotonic() - self.t0) * 1000.0

    # -- called from Lua (same thread)
    def _callback(self, fn: Any, arg: Any = None, delay: Any = 0) -> int:
        self.timer_id += 1
        heapq.heappush(self.timers, (time.monotonic() + float(delay or 0), self.timer_id, fn, arg))
        return self.timer_id

    def _cancel(self, handle: Any) -> None:
        self.cancelled.add(int(handle))

    def _issue(self, url: str, method: str, body: Any, cb: Any) -> bool:
        payload = json.dumps(_to_py(body)).encode("utf-8") if body is not None else None

        def worker() -> None:
            try:
                req = urllib.request.Request(url, data=payload, method=str(method),
                                             headers={"Content-Type": "application/json"})
                with urllib.request.urlopen(req, timeout=40) as resp:
                    self.inbox.put((cb, json.loads(resp.read()), None))
            except Exception as exc:  # noqa: BLE001
                self.inbox.put((cb, None, {"message": str(exc)}))

        threading.Thread(target=worker, daemon=True).start()
        return True

    def inject_event(self, name: str, args: dict[str, Any] | None = None) -> None:
        self.inbox.put(("event", name, args or {}))

    # -- loop
    def _table(self, value: Any) -> Any:
        if isinstance(value, dict):
            t = self.lua.table()
            for k, v in value.items():
                t[k] = self._table(v)
            return t
        if isinstance(value, list):
            t = self.lua.table()
            for i, v in enumerate(value, 1):
                t[i] = self._table(v)
            return t
        return value

    def _run(self) -> None:
        try:
            self.lua = lupa_mod.LuaRuntime(unpack_returned_tuples=True)
            g = self.lua.globals()
            g.callback = self._callback
            g.cancel_callback = self._cancel
            g.log = lambda msg: None
            http = self.lua.table()
            http.IssueRequest = self._issue
            g.HTTP = http
            w = self.lua.table()
            for k, v in self.world.items():
                w[k] = v
            w.args = self._table({"testdrive": self.hub_url, "testdrive_token": self.token})
            w.clock = self.clock
            w.chat = lambda ch, text: self.chat_log.append((ch, text))
            self.lua_world = w
            self.lua.execute(STUBS, w)
            if g.unpack is None:
                g.unpack = g.table.unpack
            self.lua.execute(AGENT.read_text(encoding="utf-8"))
            self.agent = g.PINTestDrive
            if not self.agent.Init(self.uiset):
                raise RuntimeError("agent did not activate")
            self.ready.set()
            while not self.stop_flag.is_set():
                while True:
                    try:
                        item = self.inbox.get_nowait()
                    except queue.Empty:
                        break
                    if item[0] == "event":
                        args = self._table({"event": item[1], **item[2]})
                        self.agent.OnEvent(args)
                    else:
                        cb, resp, err = item
                        cb(self._table(resp) if resp is not None else None, self._table(err) if err else None)
                now = time.monotonic()
                while self.timers and self.timers[0][0] <= now:
                    _, tid, fn, arg = heapq.heappop(self.timers)
                    if tid in self.cancelled:
                        self.cancelled.discard(tid)
                        continue
                    fn(arg)
                time.sleep(0.002)
        except BaseException as exc:  # noqa: BLE001
            self.error = exc
            self.ready.set()

    def start(self) -> "LuaAgentHost":
        self.thread.start()
        self.ready.wait(10)
        if self.error:
            raise self.error
        return self

    def stop(self) -> None:
        self.stop_flag.set()
        self.thread.join(5)

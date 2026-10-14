"""Client actions driven through the client's own Lua API (2026-10-03).

Firefall's console does not know "+Action" key commands ("Unknown command" in the client log) and the MainUI
sandbox has no System.BufferCommand, so key presses cannot be simulated. These helpers use the same Lua calls
the HUD makes instead (Player.ActivateTech for abilities/items, the interaction API for terminals, the loadout
API for battleframes), discovering at run time which names this client build exposes.
"""
from __future__ import annotations

import re
import time
from typing import Any

from ..hub import ClientCommandError
from ..session import Tandem
from ..timeline import TimelineTimeout

_cache: dict[str, Any] = {}


def members(td: Tandem, ns: str = "Player") -> list[str]:
    """Function names of an engine namespace in this client build (cached per run)."""
    key = f"api:{ns}"
    if key not in _cache:
        try:
            value = td.client("api", ns=ns) or {}
            raw = value.get("members") or []
            if isinstance(raw, dict):
                raw = list(raw.values())
            _cache[key] = [str(m).split(":")[0] for m in raw if str(m).endswith(":function")]
        except ClientCommandError:
            _cache[key] = []
    return _cache[key]


def equals(td: Tandem, fn: str, expected: list[Any], *args: Any) -> Any:
    """The expected value the client's ``fn`` returns, compared with the engine's isequal (ids are userdata)."""
    try:
        value = td.client("equals", fn=fn, args=list(args), expected=list(expected)) or {}
    except ClientCommandError:
        return None
    return value.get("match")


def not_on_client() -> set[int]:
    """Loadouts the server lists but the client's GetLoadoutList does not show."""
    return set(_cache.get("not_on_client", set()))


def loadout_candidates(td: Tandem) -> list[str]:
    found = [m for m in members(td) if re.search(r"(select|equip|switch|swap|change|set).*loadout", m, re.I)
             and not m.lower().startswith(("get", "is", "can"))]
    return found + [n for n in ("SelectLoadout", "EquipLoadout", "SwitchLoadout") if n not in found]


def equip_loadout(td: Tandem, loadout: int, world: Any = None, wait_s: float = 6.0) -> str | None:
    """Asks the client to equip ``loadout``; returns the Lua API that made the client send the request to the
    server (c2s ...SelectLoadout), or None when no API of this build did."""
    # The client's EquipLoadout wants its own id object: let the agent look it up and call it (equip_loadout op).
    # The client refuses a frame change in combat (the ability sweep leaves combat flags set): clear it first.
    leave_combat(td)
    # Firefall refuses a frame change during the swap cooldown that follows the previous one: retry a few times.
    for attempt in range(4):
        mark = td.mark("loadout:try", api="equip_loadout", loadout=loadout, attempt=attempt)
        try:
            td.client("equip_loadout", loadout=loadout)
        except ClientCommandError as exc:
            if "no loadout" in str(exc.error):
                _cache.setdefault("not_on_client", set()).add(int(loadout))
                return None
            break
        try:
            td.wait(["c2s:*SelectLoadout", "c2s:*Loadout*"], "wire", timeout=max(wait_s, 10.0), after=mark)
            return "EquipLoadout(entry.id)"
        except TimelineTimeout:
            td.sleep(10.0)
    if int(loadout) in _cache.get("not_on_client", set()):
        return None
    names = [_cache["loadout_api"]] if _cache.get("loadout_api") else loadout_candidates(td)
    for name in names:
        mark = td.mark("loadout:try", api=name, loadout=loadout)
        for args in ([loadout, world], [loadout]) if world else ([loadout],):
            try:
                td.call(f"Player.{name}", *args)
            except ClientCommandError:
                continue
            try:
                td.wait(["c2s:*SelectLoadout", "c2s:*Loadout*"], "wire", timeout=wait_s, after=mark)
            except TimelineTimeout:
                continue
            _cache["loadout_api"] = name
            return name
    return None


def in_combat(td: Tandem) -> bool | None:
    ok, value = td.try_call1("Player.IsInCombat")
    return bool(value) if ok and isinstance(value, bool) else None


def leave_combat(td: Tandem, timeout: float = 20.0) -> bool | None:
    """Clears the character's combat flags server-side and waits until the client is out of combat."""
    if not in_combat(td):
        return in_combat(td) is False or None
    td.hub.admin(td.player, "cflags 0")
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        td.sleep(1.0)
        if in_combat(td) is False:
            return True
    return False


def use_slot(td: Tandem, slot: int) -> dict[str, Any] | None:
    try:
        return td.client("activate", slot=slot)
    except ClientCommandError as exc:
        return {"error": exc.error}


def use_item(td: Tandem, item: int) -> dict[str, Any] | None:
    try:
        return td.client("activate", item=item)
    except ClientCommandError as exc:
        return {"error": exc.error}


def interact(td: Tandem, entity: Any = None) -> dict[str, Any]:
    names = [n for n in members(td) if "interact" in n.lower() and not n.lower().startswith(("get", "is", "end", "can"))]
    args: dict[str, Any] = {"entity": str(entity)} if entity is not None else {}
    for api in ([_cache["interact_api"]] if _cache.get("interact_api") else names) or [""]:
        try:
            value = td.client("interact", **args, **({"api": api} if api else {})) or {}
            _cache["interact_api"] = str(value.get("api") or "").replace("Player.", "") or None
            return value
        except ClientCommandError as exc:
            last = exc.error
    return {"error": locals().get("last") or "no interaction API"}


def end_interaction(td: Tandem) -> None:
    try:
        td.client("end_interaction", timeout=10)
    except ClientCommandError:
        pass

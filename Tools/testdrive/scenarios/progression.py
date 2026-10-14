"""Missions and inventory: lists held by both sides must contain the same things."""
from __future__ import annotations

import json

from ..scenario import scenario
from ..session import Tandem, number


@scenario("tandem.elite_cache", "Native elite cache is initialized and agrees with server rank and XP",
          tags=("smoke", "tandem"), covers=("progression.elite",), timeout=60)
def elite_cache(td: Tandem) -> None:
    server = td.server_snapshot()
    td.require(server.get("status") == "Playing", "server character is Playing")
    progression = server.get("progression") or {}
    initialization = td.call1("Player.GetEliteLevelsInfo_Init")
    td.require(isinstance(initialization, dict), "native elite initialization readable")
    for field in ("levels_per_rare", "award_frame_min_level", "revert_cost", "reroll_cost"):
        value = number(initialization.get(field))
        td.check(value is not None and value > 0, f"elite initialization {field} is populated", str(value))
    for api in ("Player.GetEliteLevelsInfo_All", "Player.GetEliteLevelsInfo_XpAndLevel"):
        value = td.call1(api)
        td.require(isinstance(value, dict), f"{api} native cache readable")
        td.agree(f"{api} rank", number(value.get("current_level")), number(progression.get("elite_rank")))
        td.agree(f"{api} XP", number(value.get("current_xp")), number(progression.get("elite_xp")))


def _ids(value) -> set[str]:
    if isinstance(value, dict):
        value = list(value.values())
    if not isinstance(value, list):
        return set()
    out = set()
    for v in value:
        if isinstance(v, (int, float, str)) and not isinstance(v, bool):
            out.add(str(int(v)) if isinstance(v, float) and v.is_integer() else str(v))
    return out


@scenario("tandem.missions", "The server's active mission is known to the client",
          tags=("smoke", "tandem"), covers=("missions",), timeout=60)
def missions(td: Tandem) -> None:
    server = td.server_snapshot("missions").get("missions") or {}
    active = server.get("active_mission_id")
    if active in (None, 0, "0"):
        td.skip("no active mission on the server; nothing to compare")
    # Mission ids are engine userdata (tostring is not the number): read the ids from the mission infos.
    snap = td.client_snapshot("missions").get("missions") or {}
    infos = snap.get("missions") or []
    if isinstance(infos, dict):
        infos = list(infos.values())
    ids = set()
    for info in infos:
        if isinstance(info, dict):
            for key in ("missionId", "mission_id", "id", "missionID"):
                if number(info.get(key)) is not None:
                    ids.add(str(int(number(info.get(key)))))
    td.note(f"client mission ids {sorted(ids)[:20]} from {len(infos)} infos, server active {active}")
    td.require(infos, "client mission infos readable", str(snap)[:300])
    if not ids:
        td.skip(f"the client's {len(infos)} mission infos carry no mission id (only names); nothing to compare")
    td.check(str(active) in ids, "client lists the server's active mission", f"{active} in {sorted(ids)[:20]}",
             sample=infos[:2])


def _holding(value, item: str) -> list[str]:
    """Every object in the dumped inventory that mentions ``item`` as a value (whole number), serialized.
    Comparing these before/after catches a new entry as well as a stacked quantity change."""
    out: list[str] = []
    target = str(item)

    def mentions(v) -> bool:
        return not isinstance(v, (dict, list, bool)) and str(v).split(".0")[0] == target

    def walk(v) -> None:
        if isinstance(v, dict):
            if any(mentions(x) for x in v.values()):
                out.append(json.dumps(v, sort_keys=True, default=str))
            for x in v.values():
                walk(x)
        elif isinstance(v, list):
            for x in v:
                walk(x)
    walk(value)
    return sorted(out)


@scenario("tandem.inventory_grant", "An item granted by the server appears in both inventories (the item is kept)",
          tags=("tandem", "fixture"), covers=("inventory", "admin.createitem"), timeout=90)
def inventory_grant(td: Tandem) -> None:
    item = td.param("item")
    if not item:
        td.skip("set --param tandem.inventory_grant.item=<item sdb id> to run this scenario")
    server_before = _holding(td.server_snapshot("inventory").get("inventory"), item)
    ok, client_inv = td.try_call1("Player.GetInventory")
    td.require(ok, "client inventory readable", str(client_inv)[:200])
    client_before = _holding(client_inv, item)
    before = td.mark("inventory:begin", item=item)
    td.admin(f"createitem {item}")
    event = td.wait(["event:ON_INVENTORY_CHANGED", "event:ON_INVENTORY_ENTRY_CHANGED", "event:ON_CACHE_INVENTORY_CHANGED"],
                    "client", timeout=15, after=before)
    td.check(event is not None, "client inventory event after the grant", event.kind)
    server_after = _holding(td.server_snapshot("inventory").get("inventory"), item)
    td.check(server_after and server_after != server_before, "server inventory gained the item",
             f"{len(server_before)} -> {len(server_after)} entries mentioning {item}")
    client_after = _holding(td.try_call1("Player.GetInventory")[1], item)
    td.check(client_after and client_after != client_before, "client inventory gained the item",
             f"{len(client_before)} -> {len(client_after)} entries mentioning {item}")
    td.note("the granted item stays in the inventory (no admin command removes items)")

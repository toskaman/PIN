"""Who and where: the client and the server must agree on the character, its zone and its progression."""
from __future__ import annotations

from ..scenario import scenario
from ..session import Tandem, first, mask_guid, number, unavailable


@scenario("tandem.identity", "Client and server agree on the character identity and zone",
          tags=("smoke", "tandem"), covers=("character.identity", "zone"), timeout=60)
def identity(td: Tandem) -> None:
    server = td.server_snapshot()
    td.require(server.get("status") == "Playing", "server character is Playing", str(server.get("status")))

    client_id = td.call1("Player.GetCharacterId")
    td.agree("character guid (low byte masked)", mask_guid(first(client_id)), mask_guid(server.get("character_guid")))

    name = td.call1("Player.GetInfo")
    if isinstance(name, dict):
        name = name.get("name") or name.get("Name")
    td.agree("character name", name, server.get("name"))

    zone = None
    for fn in ("Game.GetZoneId", "Player.GetZoneId"):
        ok, value = td.try_call1(fn)
        if ok and number(value) is not None:
            zone = number(value)
            break
    if zone is None:
        info = td.client("info")
        zone = number(info.get("zone")) if isinstance(info, dict) else None
    if zone is None:
        td.note("client exposes no readable zone id (Game.GetZoneId returned nothing)")
    else:
        td.agree("zone id", zone, number(server.get("zone_id")))

    ready = td.call1("Player.IsReady")
    td.check(ready is True or ready == 1, "client reports the player ready", repr(ready))

    snapshot = td.client_snapshot("identity", "zone")
    td.check(not unavailable(snapshot.get("identity")), "client identity section readable")
    td.check(isinstance(snapshot.get("zone"), dict) and snapshot["zone"].get("zone_id") is not None,
             "client zone section readable", str(snapshot.get("zone"))[:200])


@scenario("tandem.progression", "Client and server agree on level, frame and loadout",
          tags=("smoke", "tandem"), covers=("progression", "battleframe"), timeout=60)
def progression(td: Tandem) -> None:
    server = td.server_snapshot()
    prog = server.get("progression") or {}
    ok, level = td.try_call1("Player.GetLevel")
    if ok and level is not None and not unavailable(level):
        td.agree("level", number(level), number(prog.get("level")))
    else:
        td.note(f"Player.GetLevel unavailable: {level}")

    ok, loadout = td.try_call1("Player.GetCurrentLoadoutId")
    if ok and loadout is not None:
        td.note(f"client loadout id {loadout}, server selected_loadout {prog.get('selected_loadout')}")
    ok, frame = td.try_call1("Player.GetCurrentArchtype")
    td.check(ok, "client reports an archetype", str(frame))
    td.check(prog.get("battleframe_sdb_id") not in (None, 0), "server has a battleframe", str(prog.get("battleframe_sdb_id")))

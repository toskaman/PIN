"""Position: the client's simulation and the server's authoritative position must stay together."""
from __future__ import annotations

import time

from ..scenario import scenario
from ..session import Tandem, distance, vec3


def _client_position(td: Tandem):
    return vec3(td.call1("Player.GetPosition"))


@scenario("tandem.position", "Client and server agree on the character position at rest",
          tags=("smoke", "tandem"), covers=("movement",), timeout=60)
def position(td: Tandem) -> None:
    tolerance = float(td.param("tolerance", 2.5))
    worst = 0.0
    for i in range(3):
        client = _client_position(td)
        server = td.server_snapshot().get("position")
        td.require(client is not None, "client position readable", "Player.GetPosition returned nothing usable")
        d = distance(client, server)
        worst = max(worst, d if d is not None else float("inf"))
        if i < 2:
            td.sleep(0.5)
    td.check(worst <= tolerance, "positions agree across three samples", f"worst distance {worst:.2f} m (tolerance {tolerance})")


@scenario("tandem.teleport", "A server teleport reaches the client and both sides end at the destination",
          tags=("tandem", "fixture"), covers=("movement", "admin.tp"), timeout=90)
def teleport(td: Tandem) -> None:
    tolerance = float(td.param("tolerance", 2.5))
    offset = float(td.param("offset", 6.0))
    start = vec3(td.server_snapshot().get("position"))
    td.require(start is not None, "server position readable")
    dest = (start[0] + offset, start[1], start[2] + 0.5)
    try:
        before = td.mark("teleport:begin", destination=list(dest))
        td.admin(f"tp {dest[0]:.2f} {dest[1]:.2f} {dest[2]:.2f}")
        fixture = td.wait("fixture:admin", "fixture", where={"command": "tp *"}, timeout=5, after=before)

        server_after = vec3(td.server_snapshot().get("position"))
        td.agree("server position moved to the destination", server_after, dest, tolerance=tolerance)

        arrived = None
        deadline = time.monotonic() + td.remaining(10.0)
        while time.monotonic() < deadline:
            client = _client_position(td)
            d = distance(client, dest)
            if d is not None and d <= tolerance:
                arrived = client
                break
            td.sleep(0.25)
        td.check(arrived is not None, "client position reached the destination within 10 s",
                 f"last client position {_client_position(td)}")

        if (td.hub.status().get("wiretap") or {}).get("enabled"):
            wire = td.find("s2c:*", "wire", after=fixture.seq)
            td.check(bool(wire), "the server sent the character traffic after the teleport",
                     wire[0].kind if wire else "no s2c entry")
    finally:
        # Restore even when a step failed, outside the scenario time budget.
        td.hub.admin(td.player, f"tp {start[0]:.2f} {start[1]:.2f} {start[2]:.2f}")
    td.sleep(1.0)
    td.agree("character returned to its start", vec3(td.server_snapshot().get("position")), start, tolerance=tolerance)

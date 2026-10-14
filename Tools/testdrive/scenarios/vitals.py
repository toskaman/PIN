"""Health, damage, death and respawn, observed on both sides."""
from __future__ import annotations

import time

from ..scenario import scenario
from ..timeline import TimelineTimeout
from ..session import Tandem, number

HEALTH_KEYS = ("health", "Health", "current_health", "hp", "life")
CLIENT_HEALTH_EVENTS = ["event:ON_HEALTH_CHANGED", "event:ON_CHARACTER_VITALS_CHANGED", "event:ON_TOOK_HIT"]


def client_health(td: Tandem) -> float | None:
    ok, life = td.try_call1("Player.GetLifeInfo")
    if ok:
        value = number(life, *HEALTH_KEYS)
        if value is not None:
            return value
    ok, vitals = td.try_call1("Player.GetVitals")
    return number(vitals, *HEALTH_KEYS) if ok else None


def server_vitals(td: Tandem) -> dict:
    return td.server_snapshot().get("vitals") or {}


def wait_health(td: Tandem, expected: float, tolerance: float, seconds: float) -> float | None:
    deadline = time.monotonic() + td.remaining(seconds)
    last = None
    while time.monotonic() < deadline:
        last = client_health(td)
        if last is not None and abs(last - expected) <= tolerance:
            return last
        td.sleep(0.25)
    return last


@scenario("tandem.vitals", "Client and server agree on health at rest", tags=("smoke", "tandem"),
          covers=("vitals",), timeout=45)
def vitals(td: Tandem) -> None:
    server = server_vitals(td)
    td.require(server.get("alive") is True, "server character alive", str(server))
    health = client_health(td)
    if health is None:
        td.skip("client exposes no readable health (Player.GetLifeInfo/GetVitals)")
    td.agree("health", health, number(server.get("health")), tolerance=float(td.param("tolerance", 1.0)))


def _health_event(expected: float, tolerance: float):
    """A client health event whose payload carries ``expected`` (or no readable health at all)."""
    def predicate(entry) -> bool:
        value = number(entry.get("args"), *HEALTH_KEYS)
        return value is None or abs(value - expected) <= tolerance
    predicate.__name__ = f"health~{expected}"
    return predicate


def _own(entry) -> bool:
    return entry.char is not None


@scenario("tandem.damage_heal", "Damage dealt by the server is seen by the client after the server event; healing restores it",
          tags=("tandem", "fixture"), covers=("vitals", "combat.damage", "admin.hurtme", "admin.healme"), timeout=90)
def damage_heal(td: Tandem) -> None:
    tolerance = float(td.param("tolerance", 1.0))
    if client_health(td) is None:
        td.skip("client exposes no readable health (Player.GetLifeInfo/GetVitals)")
    start = server_vitals(td)
    td.require(start.get("alive") is True, "server character alive")
    health = number(start.get("health"))
    max_health = number(start.get("max_health")) or health
    td.require(health is not None and health > 50, "enough health to take a hit safely", f"health {health}")
    amount = int(min(float(td.param("amount", 100)), max(10.0, health * 0.25)))
    try:
        before = td.mark("damage:begin", amount=amount)
        td.admin(f"hurtme {amount}")
        fixture = td.wait("fixture:admin", "fixture", where={"command": "hurtme *"}, timeout=5, after=before)
        bus = td.wait("bus:EntityDamagedEvent", "server", where=_own, timeout=5, after=before)
        hurt = number(server_vitals(td).get("health"))
        td.check(hurt is not None and hurt < health, "server health decreased", f"{health} -> {hurt}")
        # The first client event that reports the new value must come after the server recorded the damage.
        try:
            event = td.wait(CLIENT_HEALTH_EVENTS, "client", where=_health_event(hurt, tolerance), timeout=10, after=before)
            td.check_order("fixture -> server damage event -> client health event", fixture, bus, event)
        except TimelineTimeout:
            # Some client states (e.g. right after a zone load) apply the vitals update without raising an event;
            # the value agreement below is then the evidence.
            event = bus
            td.note("no client health event within 10 s; relying on the health value")
        seen = wait_health(td, hurt, tolerance, 5.0)
        td.agree("client health after damage", seen, hurt, tolerance=tolerance)

        td.admin(f"healme {int(health - hurt) + 1}")
        healed_bus = td.wait("bus:EntityHealedEvent", "server", where=_own, timeout=5, after=bus.seq)
        restored = number(server_vitals(td).get("health"))
        td.check(restored is not None and restored >= min(health, max_health) - tolerance, "server health restored",
                 f"{hurt} -> {restored}")
        seen = wait_health(td, restored, tolerance, 5.0)
        td.agree("client health after healing", seen, restored, tolerance=tolerance)
        td.check(healed_bus is not None, "heal raised EntityHealedEvent")
    finally:
        now = number(server_vitals(td).get("health"))
        if now is not None and health is not None and now < health:
            td.hub.admin(td.player, f"healme {int(health - now) + 1}")


@scenario("tandem.death_respawn", "Death and respawn are reported to the client after the server events",
          tags=("tandem", "fixture", "destructive"), covers=("vitals", "death", "respawn", "admin.killme", "admin.respawn"),
          timeout=120)
def death_respawn(td: Tandem) -> None:
    start = server_vitals(td)
    td.require(start.get("alive") is True, "server character alive")
    try:
        before = td.mark("death:begin")
        td.admin("killme")
        died = td.wait("bus:CharacterDiedEvent", "server", where=_own, timeout=10, after=before)
        client_death = td.wait(["event:ON_DEATH", "event:ON_AWAITING_RESPAWN"], "client", timeout=15, after=before)
        td.check_order("server death -> client death event", died, client_death)
        td.check(server_vitals(td).get("alive") is False, "server reports the character dead")

        td.admin("respawn")
        respawned = td.wait("bus:PlayerRespawnedEvent", "server", where=_own, timeout=20, after=client_death.seq)
        # The real client signals a forced respawn with a status/vitals change, not always ON_SPAWN.
        client_spawn = td.wait(["event:ON_SPAWN", "event:ON_PLAYER_READY", "event:ON_REVIVE", "event:ON_CHARACTER_STATUS_CHANGED",
                                "event:ON_CHARACTER_VITALS_CHANGED"], "client", timeout=30,
                               after=respawned.seq)
        td.check_order("server respawn -> client spawn event", respawned, client_spawn)
    finally:
        if server_vitals(td).get("alive") is not True:
            td.hub.admin(td.player, "respawn")
    td.sleep(1.0)
    end = server_vitals(td)
    td.check(end.get("alive") is True, "server reports the character alive again", str(end.get("state")))
    health = client_health(td)
    if health is not None:
        td.agree("client health after respawn", health, number(end.get("health")), tolerance=float(td.param("tolerance", 1.0)))

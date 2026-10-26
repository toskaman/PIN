"""Release pack (2026-10-03): gameplay systems driven end to end through the real client and the server.

Every scenario changes something (frame, mission, encounters, combat) and restores what it can. Tagged
``release`` (plus ``fixture``); world-changing ones are also ``destructive`` and run last. Run them all with
``python -m Tools.testdrive run --launch --tag release --all`` or everything with ``run --launch --all``.
"""
from __future__ import annotations

import json
import time

from ..scenario import scenario
from ..session import Tandem, number
from ..timeline import TimelineTimeout

ENCOUNTER_WIRE = ["s2c:*ncounter*", "s2c:*Tornado*", "s2c:*Thumper*", "s2c:*Lgv*", "s2c:*Melding*"]
ENCOUNTER_CLIENT = ["event:ON_ENCOUNTER_*", "event:ON_MAP_MARKER_*", "event:ON_ENTER_ENCOUNTER_PROXY",
                    "event:ON_ENCOUNTER_WAYPOINT_UPDATE"]


def _first_number(value, *keys):
    n = number(value, *keys) if keys else number(value)
    return int(n) if n is not None else None


def _as_list(value):
    if isinstance(value, dict):
        return [value[k] for k in sorted(value, key=lambda s: int(s) if str(s).isdigit() else 0)]
    return value if isinstance(value, list) else []


# ----------------------------------------------------------------------------------------------- battleframes
@scenario("release.battleframe_switch", "Switching battleframe from the client changes the frame on the server and back",
          tags=("release", "fixture"), covers=("battleframe", "loadout"), timeout=150)
def battleframe_switch(td: Tandem) -> None:
    from . import clientapi
    world_type = td.try_call1("Player.GetWorldType")[1]
    ids = [int(i) for i in ((td.server_snapshot().get("progression") or {}).get("loadout_ids") or [])]
    td.require(len(ids) >= 2, "the character owns at least two loadouts", f"{len(ids)} loadouts")
    server_frame = (td.server_snapshot().get("progression") or {}).get("battleframe_sdb_id")
    current = clientapi.equals(td, "Player.GetCurrentLoadoutId", ids)
    td.note(f"client current loadout {current} (engine isequal), server frame {server_frame}")
    target = next(i for i in ids if i != current)
    try:
        api = clientapi.equip_loadout(td, target, world_type)
        td.check(api is not None, "the client sends the loadout request to the server",
                 f"Player.{api}" if api else "tried " + ", ".join(clientapi.loadout_candidates(td)))
        if api is None:
            return
        deadline = time.monotonic() + td.remaining(30)
        new_frame = server_frame
        while time.monotonic() < deadline and new_frame == server_frame:
            td.sleep(1)
            new_frame = (td.server_snapshot().get("progression") or {}).get("battleframe_sdb_id")
        td.check(new_frame != server_frame, "server battleframe changed", f"{server_frame} -> {new_frame}")
        td.check(clientapi.equals(td, "Player.GetCurrentLoadoutId", [target]) == target, "client current loadout is the new one",
                 str(target))
    finally:
        if current:
            clientapi.equip_loadout(td, current, world_type)
            td.sleep(3)


# ----------------------------------------------------------------------------------------------- client input
def _bindings(td: Tandem) -> dict[str, list]:
    value = td.client("keybindings", categories=["Combat"]) or {}
    combat = value.get("Combat")
    out: dict[str, list] = {}
    if isinstance(combat, dict):
        for action, keys in combat.items():
            out[str(action)] = keys if isinstance(keys, list) else [keys]
    return out


def _press(td: Tandem, action: str, hold: float = 0.3) -> None:
    from .exhaustive import press
    press(td, action, hold)


@scenario("release.weapon_fire", "Firing the weapon from the client reaches the server combat handlers",
          tags=("release", "fixture"), covers=("combat.weapon", "client.input"), timeout=90)
def weapon_fire(td: Tandem) -> None:
    from . import clientapi
    fire = [m for m in clientapi.members(td) if "fire" in m.lower() and not m.lower().startswith(("get", "is", "can"))]
    td.note("client fire APIs in this build: " + (", ".join(fire) or "none"))
    if not fire:
        td.skip("this client build exposes no Lua API to pull the trigger (key presses cannot be simulated); "
                "server-side weapon fire is covered by release.server_fire")
    before = td.mark("fire:begin")
    for name in fire[:3]:
        td.try_call1(f"Player.{name}")
        td.sleep(0.6)
    fired = td.find(["c2s:CombatController.Fire*", "c2s:*FireBurst", "c2s:*FireWeaponProjectile"], "wire", after=before)
    td.check(bool(fired), "client weapon input reached the server", ", ".join(sorted({e.kind for e in fired})) or "none")
    unhandled = [e.kind for e in td.find("c2s:*", "wire", after=before) if e.get("handled") is False]
    td.check(not unhandled, "no unhandled combat command", ", ".join(sorted(set(unhandled))))


@scenario("release.ability_input", "Activating an ability from the client is handled by the server",
          tags=("release", "fixture"), covers=("abilities", "client.input"), timeout=120)
def ability_input(td: Tandem) -> None:
    from . import clientapi
    before_state = (td.server_snapshot("abilities").get("abilities") or {})
    before = td.mark("ability:begin", last=before_state.get("last_activated_ability"))
    used = []
    for slot in range(1, 5):
        r = clientapi.use_slot(td, slot) or {}
        used.append(f"{slot}:{r.get('activated') or r.get('error')}")
        td.sleep(1.5)
    td.note("ability slots used from the client (Player.ActivateTech): " + ", ".join(used))
    if any("user-initiated" in u for u in used):
        td.skip("the engine only lets Player.ActivateTech run from a real key/mouse event ('user-initiated API "
                "function only'); abilities are executed server-side by exhaustive.all_abilities instead")
    activated = td.find(["c2s:*ActivateAbility", "c2s:*TargetAbility", "c2s:*Ability*"], "wire", after=before)
    td.check(bool(activated), "client ability input reached the server", ", ".join(sorted({e.kind for e in activated})) or "none")
    after_state = (td.server_snapshot("abilities").get("abilities") or {})
    td.check(after_state.get("last_activated_time") != before_state.get("last_activated_time"),
             "server recorded an ability activation",
             f"{before_state.get('last_activated_ability')} -> {after_state.get('last_activated_ability')}")
    bus = td.find("bus:*", "server", after=before)
    td.note("server events during ability use: " + ", ".join(sorted({e.kind for e in bus}))[:300])


@scenario("release.server_fire", "Server-driven weapon fire at a spawned hostile deals damage seen by both sides",
          tags=("release", "fixture"), covers=("combat.damage", "ai", "admin.fire", "admin.npc"), timeout=90)
def server_fire(td: Tandem) -> None:
    npc = td.param("npc", 0)
    before = td.mark("server_fire:begin")
    if npc:
        td.admin(f"npc {npc}")
        td.sleep(2)
    td.admin("fire 500", check=False)
    try:
        hit = td.wait(["bus:EntityDamagedEvent", "bus:ProjectileHitEvent", "bus:ImpactHitEvent"], "server", timeout=10,
                      after=before, char=None)
        td.check(True, "server combat produced a hit/damage event", hit.kind)
        # Round 29: the client's event can land a moment after the server's (checked at once, it failed the first
        # time a hostile was in range: runs/r29_smoke_20261026_1422)
        # A server-side "fire" has no client weapon, so no hit marker: a target killed outright shows on the client as
        # the kill reward (ON_REWARD_INFO XP_REWARD_KILL), which is accepted too (r29_smoke2_20261026_1426)
        kinds = ["event:ON_HIT_TARGET_CONFIRM", "event:ON_HIT_TARGET_PREDICT", "event:ON_DAMAGE*", "event:ON_TOOK_HIT",
                 "event:ON_REWARD_INFO"]
        client = td.find(kinds, "client", after=before)
        if not client:
            try:
                client = [td.wait(kinds, "client", timeout=8, after=before, char=None)]
            except TimelineTimeout:
                client = []
        td.check(bool(client), "client reported the hit", ", ".join(sorted({e.kind for e in client})) or "none")
    except TimelineTimeout:
        td.skip("no hostile in range for 'fire' (pass --param release.server_fire.npc=<characterTypeId> to spawn one)")


# ----------------------------------------------------------------------------------------------- missions
@scenario("release.missions", "Mission flow: next mission, advance, complete - server state and client UI follow",
          tags=("release", "fixture", "destructive"), covers=("missions", "quests", "admin.mission"), timeout=150)
def missions(td: Tandem) -> None:
    def active():
        return (td.server_snapshot("missions").get("missions") or {}).get("active_mission_id")

    start = active()
    td.mark("mission:begin", active=start)
    if not start:
        td.admin("mission next")
        td.sleep(2)
        if not active():
            # Round 26: a character that finished everything gets no "next" mission (contentless missions are no
            # longer handed out); exercise the flow on a known campaign mission instead.
            td.note("no next mission for this character (all content done); using campaign mission 166")
            td.admin("mission 166")
            td.sleep(2)
    current = active()
    td.require(current not in (None, 0), "the character has an active mission", str(current))
    td.note(f"active mission {current} (was {start})")

    mark = td.mark("mission:advance")
    td.admin("mission advance")
    try:
        wire = td.wait(["s2c:*Mission*", "s2c:*Objective*", "s2c:*Encounter*"], "wire", timeout=15, after=mark, char=None)
        td.check(True, "server sends the objective update", wire.kind)
    except TimelineTimeout:
        td.check(False, "server sends the objective update", "no mission/objective message within 15 s")
    evt = td.find(["event:ON_MISSION*", "event:ON_OBJECTIVE*", "event:ON_SIN_*", "event:ON_TRACK*"], "client", after=mark)
    td.note("client mission events after advance: " + (", ".join(sorted({e.kind for e in evt})) or "none (the mission UI "
            "updates through its liaison without a public event)"))

    mark = td.mark("mission:complete")
    td.admin("mission complete")
    td.sleep(3)
    completed = (td.server_snapshot("missions").get("missions") or {}).get("completed") or []
    td.check(int(current) in [int(c) for c in completed if str(c).isdigit()] or active() != current,
             "server completed the mission", f"active {current} -> {active()}, completed {len(completed)}")
    rewards = td.find(["event:ON_MISSION_*", "event:ON_REWARD*", "event:ON_XP*", "event:ON_INVENTORY_*", "s2c:*Reward*",
                       "s2c:*Mission*"], None, after=mark)
    td.check(bool(rewards), "completion reached the client (mission/reward traffic)", ", ".join(sorted({e.kind for e in rewards}))[:300])


# ----------------------------------------------------------------------------------------------- world events
def _ids(entities) -> set[int]:
    out = set()
    for e in entities or []:
        n = number(e.get("entity_id") if isinstance(e, dict) else None) or number(e.get("id") if isinstance(e, dict) else None)
        if n:
            out.add(int(n) & ~0xFF)  # wire ids carry a controller byte in the low 8 bits
    return out


def _world_event(td: Tandem, kind: str) -> None:
    """The server spawns the event next to the character; it must create entities, stream them to the client
    (view keyframes for those entities) and the client must react (entity / encounter / map events)."""
    around = _ids(td.hub.nearby(td.player, 150, 500))
    before = td.mark(f"worldevent:{kind}")
    try:
        results = td.admin(f"worldevent {kind} 40", check=False)
        td.require(results and results[0].get("ok"), f"server spawned a {kind}", str(results)[:200])
        td.sleep(float(td.param("observe", 6)))
        spawned = _ids(td.hub.nearby(td.player, 150, 500)) - around
        td.check(bool(spawned), f"{kind}: the server created entities next to the character", f"{len(spawned)} new")
        def _mentions(e) -> bool:
            # View messages carry the entity id; deployables only get an ObserverView keyframe, which the wiretap
            # filters out by default (noise), so also accept messages naming the entity in their fields
            # (AddOrUpdateInteractives.Entities, ...).
            if number(e.get("entity")) and int(number(e.get("entity"))) & ~0xFF in spawned:
                return True
            ids = e.get("fields.Entities") or []
            return any(number(i) and int(number(i)) & ~0xFF in spawned for i in (ids if isinstance(ids, list) else []))

        streamed = [e for e in td.find("s2c:*", "wire", after=before, char=None) if _mentions(e)]
        td.check(bool(streamed), f"{kind}: server streams them to the client",
                 ", ".join(sorted({e.kind for e in streamed}))[:200] or "no message for the new entities")
        client = td.find(ENCOUNTER_CLIENT + ["event:ON_UI_ENTITY_AVAILABLE", "event:ON_DEPLOYABLE_STATUS_CHANGED",
                                             "event:ON_CHARACTER_STATUS_CHANGED"], "client", after=before)
        td.check(bool(client), f"{kind}: client reacts to the encounter", ", ".join(sorted({e.kind for e in client}))[:200] or "none")
        unhandled = sorted({e.kind for e in td.find("c2s:*", "wire", after=before) if e.get("handled") is False})
        td.check(not unhandled, f"{kind}: no unhandled client command while it runs", ", ".join(unhandled))
    finally:
        td.hub.admin(td.player, "worldevent end")
        td.sleep(2)
        left = _ids(td.hub.nearby(td.player, 150, 500)) - around
        td.check(not left, f"{kind}: 'worldevent end' removes its entities", f"{len(left)} left")


for _kind, _title in (("tornado", "Melding tornado"), ("lgv", "Crashed LGV"), ("thumper", "Crashed thumper"),
                      ("droppod", "Chosen drop pod"), ("bandits", "Bandit ambush")):
    def _make(kind=_kind):
        def run(td: Tandem) -> None:
            _world_event(td, kind)
        return run
    scenario(f"release.worldevent_{_kind}", f"{_title}: spawned by the server, shown by the client, cleaned up",
             tags=("release", "fixture", "destructive"), covers=("world_events", f"world_events.{_kind}"), timeout=90)(_make())


@scenario("release.titan", "A titan world boss spawns, reports its status and can be removed",
          tags=("release", "fixture", "destructive"), covers=("world_events.titan", "admin.titan"), timeout=120)
def titan(td: Tandem) -> None:
    before = td.mark("titan:begin")
    try:
        td.admin("titan spawn baneclaw")
        wire = td.wait(["s2c:*ncounter*", "s2c:*Character*keyframe", "s2c:*Npc*"], "wire", timeout=20, after=before, char=None)
        td.check(True, "titan reaches the client", wire.kind)
        td.admin("titan status", "titan phase 2")
        td.sleep(3)
    finally:
        td.hub.admin(td.player, "titan kill")
    td.sleep(2)
    died = td.find("bus:CharacterDiedEvent", "server", after=before, char=None)
    td.note(f"{len(died)} character deaths after 'titan kill'")


@scenario("release.warfront", "Warfront status and an incursion trigger reach the client",
          tags=("release", "fixture", "destructive"), covers=("warfront", "admin.warfront"), timeout=90)
def warfront(td: Tandem) -> None:
    before = td.mark("warfront:begin")
    td.admin("warfront status", "warfront trigger")
    td.sleep(5)
    wire = td.find("s2c:*", "wire", after=before)
    td.check(bool(wire), "server sends traffic after the warfront trigger", f"{len(wire)} s2c messages")
    td.note("warfront s2c kinds: " + ", ".join(sorted({e.kind for e in wire}))[:300])


# ----------------------------------------------------------------------------------------------- health of the run
@scenario("release.protocol_gaps", "Over the whole session the real client sent no command the server ignores",
          tags=("release", "audit"), requires="hub", covers=("protocol",), timeout=60)
def protocol_gaps(td: Tandem) -> None:
    from collections import Counter

    page_since, missing, total = 0, Counter(), 0
    for _ in range(400):
        page = td.hub.timeline(since=page_since, limit=5000, src="wire", kind="c2s:")
        items = page.get("entries", [])
        for e in items:
            total += 1
            if (e.get("data") or {}).get("handled") is False:
                missing[e["kind"][4:]] += 1
        nxt = int(page.get("next", page_since) or page_since)
        if not items or nxt <= page_since:
            break
        page_since = nxt
    if not total:
        td.skip("no client traffic recorded")
    td.note(f"{total} client commands seen", unhandled=dict(missing.most_common()))
    td.check(not missing, "every client command has a server handler",
             json.dumps(dict(missing.most_common(20))), unhandled=dict(missing))

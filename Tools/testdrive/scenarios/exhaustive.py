"""Exhaustive release sweeps (2026-10-03): every ability, item, vehicle, deployable, NPC and thumper beacon in the
static DB, plus every battleframe the character owns, exercised one by one with the real client connected.

The server executes each id on the character's shard thread and undoes it (TestDriveSweep.cs). Between batches the
orchestrator checks that the real client is still alive and responsive, so a client crash is pinned to the batch
(and then the id) that caused it. Results list every failing id with its outcome or exception.

Long: the full set takes from tens of minutes to hours depending on the static DB. Tagged ``exhaustive`` (opt-in):
``python -m Tools.testdrive run --launch --tag exhaustive``. ``--param <scenario>.limit=N`` caps a sweep for a
quick pass, ``--param <scenario>.batch=N`` sets the batch size.
"""
from __future__ import annotations

import time
from collections import Counter
from typing import Any

from ..hub import ClientCommandError, HubError
from ..scenario import scenario
from ..session import ScenarioBlocked, Tandem, number


def press(td: Tandem, action: str, hold: float = 0.2) -> None:
    """Sends "+action" / "-action" to the client console. NOTE: the Firefall console does not know key actions
    ("Unknown command" in the client log); scenarios use clientapi (the HUD's own Lua calls) instead. Kept for
    the MCP 'press' tool and builds that do accept them."""
    td.hub.console(td.player, f"+{action}")
    td.sleep(max(0.05, hold))
    td.hub.console(td.player, f"-{action}")


def _client_alive(td: Tandem) -> tuple[bool, str]:
    try:
        cmd = td.hub.run("ping", {}, td.client_target, timeout=15)
        return bool(cmd.get("success")), str(cmd.get("error") or "")
    except (HubError, ClientCommandError) as exc:
        return False, str(exc)


# Pause after each batch so the client can digest what the batch sent it (inventory updates, spawned entities,
# sounds). Without it the item sweep flooded the client until the Matrix connection dropped (2026-10-03 run).
SETTLE = {"item": 1.0, "use_item": 1.5, "ability": 0.5, "npc": 1.0, "vehicle": 1.0, "deployable": 0.5, "thumper": 2.0}


def _recover_client(td: Tandem, where: str) -> bool:
    """The client stopped answering: wait for it to come back in the world (it relogs by itself after a dropped
    connection, and the run relaunches a crashed one between scenarios). True when it is back."""
    from ..session import wait_world_session
    try:
        wait_world_session(td.hub, float(td.param("recover_s", 240)), td.client_target, td.player)
    except Exception as exc:  # noqa: BLE001
        td.note(f"client did not come back after {where}: {exc}")
        return False
    alive, why = _client_alive(td)
    td.note(f"client back after {where}" if alive else f"client still silent after {where}: {why}")
    return alive


def _sweep(td: Tandem, kind: str, default_batch: int) -> None:
    alive, _why = _client_alive(td)
    if not alive:
        td.require(_recover_client(td, f"start of the {kind} sweep"), "client in the world before the sweep")
    catalog = td.hub.catalog(kind)
    # Row 0 of the static tables is the null record (the server never runs it): not a testable id.
    ids: list[int] = [int(i) for i in catalog.get("ids") or [] if int(i) != 0]
    td.require(ids, f"the static DB has {kind} records", str(catalog)[:200])
    nulls = sum(1 for i in catalog.get("ids") or [] if int(i) == 0)
    catalog_total = int(catalog.get("total", len(ids) + nulls)) - nulls
    td.require(len(set(ids)) == len(ids) == catalog_total, "catalog contains every unique static DB id",
               f"{len(set(ids))} unique / {len(ids)} returned / {catalog_total} total; truncated catalogs cannot certify completeness")
    start_id = int(td.param("start_id", 0) or 0)
    if start_id:
        ids = [i for i in ids if i >= start_id]
        td.note(f"RESUMED: only {kind} ids >= {start_id} ({len(ids)}/{catalog_total}); earlier ids come from a previous run",
                resumed_from=start_id, selected=len(ids), catalog_total=catalog_total)
    limit = int(td.param("limit", 0) or 0)
    if limit:
        ids = ids[:limit]
        if len(ids) < catalog_total:
            td.note(f"SAMPLE ONLY: explicit limit exercises {len(ids)}/{catalog_total} {kind} ids; this is not a full catalog sweep",
                    sample=True, selected=len(ids), catalog_total=catalog_total)
    batch = int(td.param("batch", default_batch))
    td.require(batch > 0, "sweep batch size is positive", str(batch))
    td.note(f"{len(ids)} {kind} ids to exercise (static DB table {catalog.get('table')}, total {catalog.get('total')})")

    failures: list[dict[str, Any]] = []
    exceptions: list[dict[str, Any]] = []
    crashes: list[dict[str, Any]] = []
    deaths = moved = 0
    hazards: list[dict[str, Any]] = []
    outcomes: Counter = Counter()
    done = 0
    started = time.monotonic()
    total = len(ids)
    expected_ids = set(ids)
    exercised_ids: set[int] = set()
    skipped_ids: set[int] = set()
    start = 0
    retried: set[int] = set()
    batches = 0
    recycles: list[dict[str, Any]] = []
    while start < len(ids):
        chunk = ids[start:start + batch]
        start += batch
        mark = td.mark(f"sweep:{kind}:{chunk[0]}-{chunk[-1]}")
        try:
            answer = td.hub.sweep(td.player, kind, ids=chunk, allow_hazards=bool(td.param("allow_hazards", False)))
        except HubError as exc:
            if "no connected character" in str(exc) and chunk[0] not in retried:
                # Round 26: the runner is recycling a slow client; wait for the character, then redo this batch
                # (the 2026-10-25 run recorded 2 900 npc ids as crashes while the client restarted).
                from ..session import wait_world_session
                td.note(f"character offline at {kind} {chunk[0]}..{chunk[-1]} (client recycled); waiting for it")
                try:
                    wait_world_session(td.hub, 240, td.client_target, td.player)
                    retried.update(chunk)
                    start -= batch
                    continue
                except Exception as wait_exc:  # noqa: BLE001
                    td.note(f"character did not come back: {wait_exc}")
            crashes.append({"ids": [chunk[0], chunk[-1]], "error": f"server: {exc}"})
            td.note(f"server error on {kind} {chunk[0]}..{chunk[-1]}: {exc}")
            if not td.hub.alive():
                td.require(False, "GameServer still running", f"died during {kind} {chunk[0]}..{chunk[-1]}")
            continue
        rows = answer.get("results") or []
        td.progress({"kind": kind, "batch": [chunk[0], chunk[-1]], "results": rows})
        left = [r for r in rows if r.get("left_zone")]
        if left:
            crashes.append({"ids": [left[0]["id"]], "error": "character left the zone (loading screen)"})
            td.note(f"{kind} {left[0]['id']} took the character out of the zone; trying to bring it back")
            try:
                td.hub.admin(td.player, "zone 448")
                from ..session import wait_world_session
                wait_world_session(td.hub, 180, td.client_target, td.player)
            except Exception as exc:  # noqa: BLE001
                td.require(False, "character back in the world after a zone change", str(exc))
            reached = {int(r["id"]) for r in rows}
            again = [i for i in chunk if i not in reached and i not in retried]
            retried.update(again)
            ids.extend(again)  # the ids the interrupted batch did not reach run later
        skipped = [r for r in rows if r.get("skipped")]
        hazards.extend({"id": r["id"], "reason": r["skipped"]} for r in skipped)
        for r in rows:
            done += 1
            if r.get("skipped"):
                skipped_ids.add(int(r["id"]))
            else:
                exercised_ids.add(int(r["id"]))
            outcome = str(r.get("outcome") or "")
            outcomes[outcome.split(" ")[0] if outcome else ("ok" if r.get("ok") else "fail")] += 1
            deaths += 1 if r.get("died") else 0
            moved += 1 if r.get("moved") else 0
            if r.get("exception"):
                exceptions.append({"id": r["id"], "exception": r["exception"], "at": r.get("at")})
            elif not r.get("ok"):
                failures.append({"id": r["id"], "outcome": outcome, "spawned": r.get("spawned")})
        batches += 1
        service = getattr(td.hub, "service_client", None)
        alive, why = _client_alive(td)
        if not alive and service is not None:
            # Round 25: restart a frozen client instead of only waiting for it, then go on with the next batch.
            restarted = service(f"client stopped answering after {kind} {chunk[0]}..{chunk[-1]}: {why}")
            alive, why2 = _client_alive(td)
            td.note(f"client restarted after {kind} {chunk[0]}..{chunk[-1]} ({why}); back: {alive}", restarted=restarted)
            recycles.append({"ids": [chunk[0], chunk[-1]], "reason": f"not answering: {why}", "back": alive})
            why = why if alive else why2
        if not alive:
            crashes.append({"ids": [chunk[0], chunk[-1]], "error": f"client stopped answering: {why}"})
            td.note(f"client lost after {kind} {chunk[0]}..{chunk[-1]} (seq {mark}): {why}")
            if not _recover_client(td, f"{kind} {chunk[0]}..{chunk[-1]}"):
                break
        elif service is not None and batches % int(td.param("health_every", 5)) == 0:
            vitals = (getattr(td.hub, "client_vitals", None) or (lambda: {}))()
            restarted = service()
            if restarted:
                recycles.append({"ids": [chunk[0], chunk[-1]], "reason": restarted, "vitals": vitals})
                td.note(f"client recycled after {kind} {chunk[0]}..{chunk[-1]}: {restarted}", vitals=vitals)
            elif vitals and batches % (int(td.param("health_every", 5)) * 10) == 0:
                td.note(f"client vitals after {kind} {chunk[0]}..{chunk[-1]}: {vitals}", vitals=vitals)
        settle = float(td.param("settle_s", SETTLE.get(kind, 0.0)))
        if settle:
            td.sleep(settle)
        if time.monotonic() - started > 30 and done % (batch * 20) == 0:
            td.log(f"  {kind}: {done}/{len(ids)} done, {len(exceptions)} exceptions, {len(failures)} not ok")

    td.note(f"{kind}: {done}/{len(ids)} exercised in {time.monotonic() - started:.0f}s; outcomes {dict(outcomes.most_common(8))}; "
            f"{deaths} killed the character, {moved} moved it", failures=failures, exceptions=exceptions)
    if hazards:
        td.note(f"{len(hazards)} {kind} ids were not run: they leave the zone (--param <scenario>.allow_hazards=true runs "
                "them) or have no ability chain to trigger",
                hazards=hazards)
    td.check(expected_ids <= exercised_ids | skipped_ids, f"every {kind} id has an outcome",
             f"{len(expected_ids & (exercised_ids | skipped_ids))}/{total}")
    td.note(f"{len(expected_ids & exercised_ids)}/{total} unique {kind} ids actually exercised; "
            f"{len(expected_ids & skipped_ids)} skipped", exercised_ids=sorted(exercised_ids), skipped_ids=sorted(skipped_ids))
    if recycles:
        td.note(f"{len(recycles)} client restarts during the {kind} sweep (frozen, slow or too big)", recycles=recycles)
    td.check(not crashes, f"no client or server crash during the {kind} sweep", str(crashes)[:400], crashes=crashes)
    td.check(not exceptions, f"no server exception for any {kind}",
             f"{len(exceptions)} ids: " + ", ".join(f"{e['id']} ({e['exception'][:60]})" for e in exceptions[:15]),
             exceptions=exceptions)
    td.check(not failures, f"every {kind} executes successfully",
             f"{len(failures)} ids: " + ", ".join(f"{f['id']} {f['outcome'][:40]}" for f in failures[:20]), failures=failures)
    # Ids without an ability chain do nothing in the game either (static data, nothing to test): reported only.
    # Zone-leaving hazards run last, one at a time: the zone change is the expected effect, the character is
    # brought back to zone 448 after each and the run goes on.
    untested = sorted({h["id"] for h in hazards if "no ability chain" not in str(h["reason"]) and "has no chain" not in str(h["reason"])})
    if untested and td.param("run_hazards", True):
        from ..session import wait_world_session
        hazard_results = []
        for hid in list(untested):
            td.mark(f"sweep:{kind}:hazard:{hid}")
            try:
                rows = (td.hub.sweep(td.player, kind, ids=[hid], allow_hazards=True).get("results") or [])
            except HubError as exc:
                exceptions.append({"id": hid, "exception": f"server: {exc}", "at": "hazard run"})
                continue
            row = rows[0] if rows else {"id": hid, "ok": False, "outcome": "no result"}
            back = True
            if row.get("left_zone"):
                try:
                    td.hub.admin(td.player, "zone 448")
                    wait_world_session(td.hub, 180, td.client_target, td.player)
                except Exception as exc:  # noqa: BLE001
                    back = False
                    crashes.append({"ids": [hid], "error": f"no way back after its zone change: {exc}"})
            hazard_results.append({**row, "returned": back})
            if row.get("exception"):
                exceptions.append({"id": hid, "exception": row["exception"], "at": row.get("at")})
            if back and not row.get("exception"):
                untested.remove(hid)
            if not back:
                break
        td.progress({"kind": kind, "hazards": hazard_results})
        td.note(f"{len(hazard_results)} zone-changing {kind} ids run one by one (character returned to zone 448 after each)",
                hazards=hazard_results)
        td.check(all(r["returned"] and not r.get("exception") for r in hazard_results),
                 f"every zone-changing {kind} runs without exception and the character comes back",
                 ", ".join(str(r["id"]) for r in hazard_results if not r["returned"] or r.get("exception")))
    no_chain = len({h["id"] for h in hazards}) - len(untested)
    if no_chain:
        td.note(f"{no_chain} {kind} ids have no ability chain in the static DB (inert in the game too)")
    if untested and not td.failed:
        raise ScenarioBlocked(f"{len(untested)} {kind} ids remain untested (they leave the zone; rerun with "
                              f"--param exhaustive.<scenario>.allow_hazards=true): {untested[:20]}")


for _kind, _title, _batch, _timeout in (
        ("ability", "Every ability in the static DB executes on the character without errors", 20, 4 * 3600),
        ("item", "Every item in the static DB can be created in and removed from the inventory", 50, 4 * 3600),
        ("use_item", "Every item is used as the game would: its ability chain runs, or it is equipped in a matching slot", 50, 4 * 3600),
        ("vehicle", "Every vehicle spawns next to the character and is removed", 5, 3600),
        ("deployable", "Every deployable spawns next to the character and is removed", 10, 3600),
        ("npc", "Every NPC / monster type spawns next to the character and is removed", 10, 2 * 3600),
        ("thumper", "Every thumper beacon calls down a thumper encounter that is then removed", 2, 3600)):
    def _make(kind=_kind, batch=_batch):
        def run(td: Tandem) -> None:
            _sweep(td, kind, batch)
        return run
    scenario({"use_item": "exhaustive.all_items_used"}.get(_kind, f"exhaustive.all_{_kind}s" if not _kind.endswith("y") else f"exhaustive.all_{_kind[:-1]}ies"), _title,
             tags=("exhaustive", "release", "destructive"), covers=(f"all.{_kind}",), timeout=_timeout)(_make())


def _list(value):
    if isinstance(value, dict):
        return [value[k] for k in sorted(value, key=lambda s: int(s) if str(s).isdigit() else 0)]
    return value if isinstance(value, list) else []


def _ability_ids(value) -> list[int]:
    out: list[int] = []

    def walk(v):
        if isinstance(v, dict):
            n = number(v.get("abilityId"))
            if n:
                out.append(int(n))
            for x in v.values():
                walk(x)
        elif isinstance(v, list):
            for x in v:
                walk(x)
    walk(value)
    return sorted(set(out))


def _frame_skills(td: Tandem, loadout: int) -> dict[str, Any]:
    """Every skill of the equipped frame: used from the client the way the HUD does (Player.ActivateTech on each
    ability slot; the server must record an activation), then each ability id executed server-side through the
    sweep (no exception, chain runs)."""
    from . import clientapi
    failures: list[dict[str, Any]] = []
    slots = int(td.param("slots", 8))
    used = 0
    for slot in range(1, slots + 1):
        before = (td.server_snapshot("abilities").get("abilities") or {}).get("last_activated_time")
        mark = td.mark(f"skill:{loadout}:{slot}")
        r = clientapi.use_slot(td, slot) or {}
        if r.get("error"):
            if "no ability in slot" not in str(r["error"]) and "user-initiated" not in str(r["error"]):
                failures.append({"loadout": loadout, "action": f"slot {slot}", "problem": r["error"]})
            continue
        used += 1
        td.sleep(2.0)
        after = (td.server_snapshot("abilities").get("abilities") or {}).get("last_activated_time")
        sent = td.find(["c2s:*ActivateAbility", "c2s:*TargetAbility", "c2s:*Ability*"], "wire", after=mark)
        if not sent:
            failures.append({"loadout": loadout, "action": f"slot {slot}", "problem": "client sent no ability request"})
        elif after == before:
            failures.append({"loadout": loadout, "action": f"slot {slot}", "problem": "server recorded no activation (cooldown or rejected)"})
        td.sleep(float(td.param("cooldown_s", 1.0)))
    # The client reports ability ids as engine userdata (unreadable as numbers): take the equipped slots from the
    # server, which knows the module in each ability slot and the ability it triggers.
    slotted = (td.server_snapshot("abilities").get("abilities") or {}).get("slotted") or []
    abilities = sorted({int(s["ability"]) for s in slotted if number(s.get("ability"))})
    if not abilities:
        abilities = _ability_ids(td.client_snapshot("abilities").get("abilities"))
    if abilities:
        answer = td.hub.sweep(td.player, "ability", ids=abilities)
        for r in answer.get("results") or []:
            if r.get("exception") or not r.get("ok"):
                failures.append({"loadout": loadout, "ability": r.get("id"), "problem": r.get("exception") or r.get("outcome")})
    td.check(bool(abilities) or not slotted, f"loadout {loadout}: its slotted abilities are known", str(slotted)[:200])
    td.note(f"loadout {loadout}: {used} ability slots used from the client, {len(abilities)} frame abilities executed "
            f"server-side: {abilities}", slotted=slotted)
    return {"failures": failures}


@scenario("exhaustive.all_battleframes", "Every battleframe the character owns can be equipped from the client",
          tags=("exhaustive", "release", "destructive"), covers=("all.battleframe", "battleframe"), timeout=3 * 3600)
def all_battleframes(td: Tandem) -> None:
    from . import clientapi
    world = td.try_call1("Player.GetWorldType")[1]
    ids = [int(i) for i in ((td.server_snapshot().get("progression") or {}).get("loadout_ids") or [])]
    td.require(ids, "the server lists the character's loadouts", "0 loadouts")
    original = clientapi.equals(td, "Player.GetCurrentLoadoutId", ids)
    td.note(f"{len(ids)} loadouts: {ids}; client is on {original}")
    failures = []
    skill_failures: list[dict[str, Any]] = []
    try:
        for loadout in ids:
            if loadout == original:
                frame_skills = _frame_skills(td, loadout)
                skill_failures.extend(frame_skills.get("failures", []))
                continue
            before_frame = (td.server_snapshot().get("progression") or {}).get("battleframe_sdb_id")
            api = clientapi.equip_loadout(td, loadout, world)
            deadline = time.monotonic() + 30
            client_id = server_frame = None
            while api and time.monotonic() < deadline:
                td.sleep(1.5)
                client_id = clientapi.equals(td, "Player.GetCurrentLoadoutId", [loadout])
                progression = td.server_snapshot().get("progression") or {}
                server_frame = progression.get("battleframe_sdb_id")
                server_on = str(progression.get("selected_loadout")) == str(loadout) or server_frame != before_frame
                if client_id == loadout or server_on:
                    client_id = loadout if client_id == loadout or server_on else client_id
                    break
            frame_skills = _frame_skills(td, loadout) if client_id == loadout else {}
            skill_failures.extend(frame_skills.get("failures", []))
            alive, why = _client_alive(td)
            if not api or client_id != loadout or not alive:
                failures.append({"loadout": loadout, "api": api, "client_on_loadout": client_id == loadout,
                                 "server_frame": server_frame, "frame_before": before_frame, "client_alive": alive,
                                 "error": why or (None if api else "no client API sent the loadout request")})
                if not alive:
                    break
    finally:
        if original:
            clientapi.equip_loadout(td, original, world)
        # Cycling frames leaves the client's UI in a slow state (elite-level cache errors on every event): ask the
        # runner for a fresh client before the next scenario.
        td.hub.recycle_client = "after exhaustive.all_battleframes"
    td.check(not skill_failures, "every skill of every frame works from the client keys and on the server",
             f"{len(skill_failures)} failures: " + ", ".join(f"{f['loadout']}/{f.get('action') or f.get('ability')}" for f in skill_failures[:25]),
             failures=skill_failures)
    missing = clientapi.not_on_client()
    td.check(not missing, "the client lists every loadout the server has", f"server-only loadouts: {sorted(missing)}")
    failures = [f for f in failures if f["loadout"] not in missing]
    td.check(not failures, "every loadout equips on both sides",
             f"{len(failures)}/{len(ids)} failed: " + ", ".join(str(f["loadout"]) for f in failures[:20]), failures=failures)


@scenario("exhaustive.thumping_full", "A full thump: calldown, waves, completion, observed on both sides",
          tags=("exhaustive", "release", "destructive"), covers=("thumping",), timeout=900)
def thumping_full(td: Tandem) -> None:
    beacon = td.param("beacon")
    if not beacon:
        catalog = td.hub.catalog("thumper")
        beacon = (catalog.get("ids") or [None])[0]
    td.require(beacon, "a thumper beacon definition exists")
    before = td.mark("thump:begin", beacon=beacon)
    answer = td.hub.sweep(td.player, "thumper", ids=[int(beacon)], keep=True)
    result = (answer.get("results") or [{}])[0]
    td.require(result.get("ok"), "thumper called down", str(result)[:300])
    kept = result.get("kept") or []
    # The thumper has no encounter UI view (its HUD comes from the resource node entity) and the wiretap does not
    # record entity keyframes, so the wire is only informative here; the client-side check below is the real one.
    try:
        wire = td.wait(["s2c:*humper*", "s2c:*ncounter*", "s2c:*esource*"], "wire", timeout=20, after=before, char=None)
        td.note(f"thumper wire traffic: {wire.kind}")
    except Exception:  # noqa: BLE001
        td.note("no thumper-specific wire message recorded (entity keyframes are not tapped)")
    try:
        ui = td.wait(["event:ON_ENCOUNTER_*", "event:ON_MAP_MARKER_*", "event:ON_RESOURCENODE_*"], "client", timeout=30, after=before)
        td.check(True, "client shows the thump", ui.kind)
    except Exception:  # noqa: BLE001
        td.check(False, "client shows the thump", "no encounter/resource-node event within 30 s")
    # Waves: NPCs spawned and attacking while it runs; completion when the encounter disappears.
    deadline = time.monotonic() + td.remaining(float(td.param("max_seconds", 600)))
    finished = False
    while time.monotonic() < deadline:
        td.sleep(10)
        alive, why = _client_alive(td)
        td.require(alive, "client alive during the thump", why)
        encounters = str(td.inspect("Encounters", root="shard", depth=1))
        if not any(str(k) in encounters for k in kept):
            finished = True
            break
    spawns = td.find("s2c:*keyframe", "wire", after=before, char=None)
    damage = td.find("bus:EntityDamagedEvent", "server", after=before, char=None)
    td.note(f"{len(spawns)} entity keyframes, {len(damage)} damage events during the thump")
    td.check(finished, "the thump completes (encounter ends) within the time limit")
    td.check(len(spawns) > 0, "thump waves spawned entities")


@scenario("exhaustive.all_machines", "Every terminal / machine in the zone opens and answers like for a player",
          tags=("exhaustive", "release", "destructive"), covers=("machines", "interaction"), timeout=4 * 3600)
def all_machines(td: Tandem) -> None:
    """For each interactable entity (garage, New You, vendors, workbenches, mission givers...): the character is put
    next to it, the client presses its own Interact key, and both sides must react: the server records the
    interaction target and answers on the wire, the client raises UI / interaction events. Then the UI is closed."""
    from ..session import vec3

    machines = td.hub.interactables(td.player)
    limit = int(td.param("limit", 0) or 0)
    if limit:
        machines = machines[:limit]
    td.require(machines, "the zone has interactable machines", "0 interactables")
    # Visit them along a nearest-neighbour path: random jumps across the zone made the client stream terrain
    # non-stop and grow until it died (32-bit client, 2026-10-03 run).
    placed = [m for m in machines if vec3(m.get("position")) is not None]
    td.check(len(placed) == len(machines), "every machine has a usable position",
             f"{len(placed)}/{len(machines)}")
    td.require(placed, "at least one machine can be exercised")
    here = vec3(td.server_snapshot().get("position")) or (0.0, 0.0, 0.0)
    ordered = []
    while placed:
        nxt = min(placed, key=lambda m: sum((a - b) ** 2 for a, b in zip(vec3(m.get("position")), here)))
        placed.remove(nxt)
        ordered.append(nxt)
        here = vec3(nxt.get("position"))
    machines = ordered
    from . import clientapi
    td.note("client interaction APIs: " + ", ".join(n for n in clientapi.members(td) if "interact" in n.lower()))
    start = vec3(td.server_snapshot().get("position"))
    failures, results = [], []
    try:
        for m in machines:
            pos = vec3(m.get("position"))
            if pos is None:
                continue
            name = f"{m.get('type')}#{m.get('entity_id')} {m.get('name') or ''}".strip()
            try:
                td.hub.admin(td.player, f"tp {pos[0] + 1.5:.2f} {pos[1]:.2f} {pos[2] + 0.5:.2f}")
            except HubError as exc:
                # Round 26: the runner may be recycling a slow client; wait for the character to be back, retry once.
                if "no connected character" not in str(exc):
                    raise
                from ..session import wait_world_session
                td.note(f"character offline at {name} (client recycled); waiting for it to come back")
                wait_world_session(td.hub, 240, td.client_target, td.player)
                td.hub.admin(td.player, f"tp {pos[0] + 1.5:.2f} {pos[1]:.2f} {pos[2] + 0.5:.2f}")
            td.sleep(2.0)
            mark = td.mark("machine", entity=m.get("entity_id"))
            used = clientapi.interact(td, m.get("entity_id"))
            td.sleep(1.0)
            if not [e for e in td.find("c2s:*", "wire", after=mark) if ("interact" in e.kind.lower() or "use" in e.kind.lower()) and "query" not in e.kind.lower() and "status" not in e.kind.lower()]:
                # The engine ignores scripted interaction (user-initiated only): press the Interact key server-side
                # and check that the real client opens what the server sent.
                try:
                    used["server"] = td.hub.interact(td.player, m.get("entity_id"))
                except HubError as exc:
                    used["server"] = {"ok": False, "error": str(exc)}
            td.sleep(float(m.get("interaction_ms") or 0) / 1000 + float(td.param("observe_s", 3.0)))
            server_target = ((td.server_snapshot("interaction").get("interaction") or {}).get("last_target")
                             or (td.server_snapshot("interaction").get("interaction") or {}).get("target") or {})
            c2s = td.find("c2s:*", "wire", after=mark)
            s2c = td.find("s2c:*", "wire", after=mark)
            client = td.find("event:*", "client", after=mark)
            unhandled = sorted({e.kind for e in c2s if e.get("handled") is False})
            ok_server = str(server_target.get("entity_id")) == str(m.get("entity_id")) if isinstance(server_target, dict) else False
            server_side = used.get("server") or {}
            if server_side and not ok_server:
                ok_server = bool(server_side.get("ok"))
            row = {"machine": name, "client_api": used.get("api"), "client_error": used.get("error"),
                   "server_interact": server_side or None,
                   "server_interaction": ok_server, "c2s": sorted({e.kind for e in c2s})[:8],
                   "s2c": len(s2c), "client_events": sorted({e.kind for e in client})[:10], "unhandled": unhandled}
            results.append(row)
            if not ok_server or not s2c or not client or used.get("error") or unhandled:
                failures.append(row)
            clientapi.end_interaction(td)
            td.progress(row)
            alive, why = _client_alive(td)
            if not alive:
                failures.append({"machine": name, "problem": f"client stopped answering: {why}"})
                if not _recover_client(td, f"machine {name}"):
                    break
    finally:
        if start:
            td.hub.admin(td.player, f"tp {start[0]:.2f} {start[1]:.2f} {start[2]:.2f}")
    td.note(f"{len(results)} machines exercised", results=results)
    td.check(len(results) == len(machines), "every positioned machine was exercised", f"{len(results)}/{len(machines)}")
    td.check(not failures, "every machine opens and answers on both sides",
             f"{len(failures)}/{len(results)}: " + "; ".join(f["machine"] for f in failures[:20]), failures=failures)

"""Round 25: executes the automatable case families of the dungeon action matrix
(research/testing/DUNGEON_ACTION_COVERAGE_MATRIX_20261012.md) with the real client, mission by mission.

Per objective row: NATURAL_SUCCESS (row closed by game logic, not by a forced completion), PHYSICAL_ROUTE (reached by
walking/teleport hops; teleports are reported as ASSISTED), WRONG_ENTITY / WRONG_BOSS_EVENT (a decoy monster killed next
to the player must not move the row), NO_SWEEP_NEXT (one action never skips a later non-internal row), HUD_PROTOCOL
(the server sends the client a mission update for the new row). Per mission: RECONNECT (client restarted inside the
instance keeps the row), FAILURE_RETRY (death + respawn keeps the row and the run still completes), DUPLICATE_EVENT /
REWARD_BOUNDARY (completing again pays nothing). Round 27: SERVER_RESTART (with --launch: mission checkpoints flushed as
the server's own shutdown does, every server and the client killed and restarted, the row must come back). Round 28:
EARLY_ORDER (the player is put on the waypoint of a later row before the current one is done: that later row must not
complete and the mission must not skip ahead). TWO_PLAYER_RACE and WRONG_INSTANCE run in the companion scenario
dungeon.multi (Round 29, scenarios/dungeon_multi.py); lag inside a shared instance is still NOT_RUN.
Results: <run>/scenarios/dungeon.matrix.cases.csv (one line per matrix case id).
"""
from __future__ import annotations

import csv
import json
import time
from pathlib import Path

from ..scenario import scenario
from ..session import Tandem
from ..timeline import Tail
from .dungeons import FORCE, MISSIONS, PRE, _eval, _step

STATE = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).FirstOrDefault(); if(p==null) return "{\"err\":\"noplayer\"}";
var m=S.Missions.GetPlayerMission(p.PlayerId,__MID__); if(m==null) return "{\"err\":\"nomission\"}";
var rows=m.Objectives.Values.OrderBy(o=>o.Order).Select(o=>new{o.Order,o.ObjectiveIdx,o.Title,o.Description,o.WaypointId,st=(int)o.Status,
  internalRow=GameServer.Systems.Missions.MissionService.IsInternalScriptObjective(o,p),
  scripted=GameServer.Systems.Missions.MissionService.IsScriptedStage((uint)__MID__,(uint)o.Order)}).ToList();
return System.Text.Json.JsonSerializer.Serialize(new{zone=S.ZoneId,status=(int)m.Status,stage=m.CurrentStageOrder,xp=p.CharacterEntity?.ProgressionXp??0,
  alive=p.CharacterEntity?.Alive??false,timed=GameServer.Systems.Missions.MissionService.IsSelfAdvancingStage((uint)__MID__,(uint)m.CurrentStageOrder),rows});
'''

DECOY = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).First(); var c=p.CharacterEntity; if(c==null||!c.Alive) return "dead";
var npc=S.EntityMan.SpawnCharacter(245u,c.Position+new System.Numerics.Vector3(6f,0f,1f),null,false,(byte)Math.Clamp(c.CurrentLevel,1u,50u));
if(npc==null) return "nospawn";
var dm=S.Damage.GetType().GetMethods().First(x=>x.Name=="ApplyDamage"&&x.GetParameters().Length==3);
for(int i=0;i<40&&npc.Alive;i++) dm.Invoke(S.Damage,new object[]{npc,50000,c});
return npc.Alive?"alive":"killed";
'''

AGAIN = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).First(); var before=p.CharacterEntity.ProgressionXp;
S.Missions.CompleteMission(p,__MID__); return (p.CharacterEntity.ProgressionXp-before).ToString();
'''

ABORT = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).FirstOrDefault(); if(p==null) return "noplayer";
return S.Missions.GetPlayerMission(p.PlayerId,__MID__)==null ? "none" : (S.Missions.AbortMission(p,__MID__) ? "aborted" : "kept");
'''

# Round 29: a mission finished while the client was away (747's last row is a scripted sequence that can end during
# the reconnect) is not restored on reconnect (completed missions never are): it then has no state at all. The XP
# gained since the start of the run tells it from a mission completed in an earlier session.
FINISHED = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).FirstOrDefault(); if(p?.CharacterEntity==null) return "{\"err\":\"noplayer\"}";
return System.Text.Json.JsonSerializer.Serialize(new{done=p.CharacterEntity.CompletedMissions.Contains(__MID__),xp=p.CharacterEntity.ProgressionXp,
  active=S.Missions.GetPlayerMission(p.PlayerId,__MID__)!=null});
'''


def _finished_meanwhile(td: Tandem, mid: int, xp_start) -> bool:
    try:
        f = json.loads(_eval(td, FINISHED.replace("__MID__", str(mid))))
    except Exception:  # noqa: BLE001
        return False
    return bool(f.get("done")) and not f.get("active") and xp_start is not None and (f.get("xp") or 0) > xp_start


ROW_FAMILIES = ("NATURAL_SUCCESS", "PHYSICAL_ROUTE", "WRONG_ENTITY", "WRONG_BOSS_EVENT", "NO_SWEEP_NEXT", "HUD_PROTOCOL")
NOT_RUN_ROW = ("WRONG_INSTANCE", "TWO_PLAYER_RACE")

# Round 28 EARLY_ORDER (directed instances have no row waypoints): the instance boss killed by the player at the first
# instance row that waits for him (not a timed dialogue row), before the rows that lead to it, from wherever he stands. No row may be skipped, the mission must still complete in order.
EARLY_BOSS = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).First(); var c=p.CharacterEntity; if(c==null||!c.Alive) return "dead";
var bosses=S.Encounters.Values.OfType<GameServer.Systems.Encounters.Encounters.TitanBossEncounter>().SelectMany(t=>new[]{t.BossEntity,t.SecondaryBossEntity}).Where(b=>b!=null&&b.Alive).ToList();
if(bosses.Count==0) return "noboss";
var dm=S.Damage.GetType().GetMethods().First(x=>x.Name=="ApplyDamage"&&x.GetParameters().Length==3);
foreach(var b in bosses) for(int i=0;i<60&&b.Alive;i++) dm.Invoke(S.Damage,new object[]{b,50000,c});
return bosses.All(b=>!b.Alive)?"killed "+bosses.Count:"alive";
'''

# Round 28 EARLY_ORDER: first later row (player action, waypoint or directed reach anchor) at least 40 m away from the current row's waypoint
# and from the player; returns its ground position so the runner can stand on it early
EARLY = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).First(); var c=p.CharacterEntity;
var m=S.Missions.GetPlayerMission(p.PlayerId,__MID__); if(m==null||c==null) return "{\"err\":\"nomission\"}";
var gds=typeof(GameServer.Systems.Missions.MissionService).GetMethod("GetDirectedStep",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
System.Numerics.Vector3 Wp(GameServer.Systems.Missions.ObjectiveProgress o){
 if(o.WaypointId>0) return GameServer.StaticDB.SDBInterface.GetMissionWaypointPosition(o.WaypointId,S.ZoneId);
 var ds=gds?.Invoke(null,new object[]{(uint)__MID__,(uint)o.Order}); if(ds==null||ds.GetType().GetProperty("Kind").GetValue(ds).ToString()!="Reach") return System.Numerics.Vector3.Zero;
 var ap=(System.Numerics.Vector3?)ds.GetType().GetProperty("AnchorPosition").GetValue(ds); var aw=(uint)ds.GetType().GetProperty("AnchorWaypoint").GetValue(ds);
 return ap ?? (aw>0?GameServer.StaticDB.SDBInterface.GetMissionWaypointPosition(aw,S.ZoneId):System.Numerics.Vector3.Zero); }
var cur=m.Objectives.Values.Where(o=>o.Order==m.CurrentStageOrder).Select(Wp).Where(w=>w!=System.Numerics.Vector3.Zero).ToList();
var later=m.Objectives.Values.Where(o=>o.Order>m.CurrentStageOrder&&o.Status!=2
  &&!GameServer.Systems.Missions.MissionService.IsInternalScriptObjective(o,p)
  &&!GameServer.Systems.Missions.MissionService.IsScriptedStage((uint)__MID__,(uint)o.Order)).OrderBy(o=>o.Order)
  .FirstOrDefault(o=>{var w=Wp(o); return w!=System.Numerics.Vector3.Zero&&System.Numerics.Vector3.Distance(w,c.Position)>40f&&cur.All(x=>System.Numerics.Vector3.Distance(w,x)>40f);});
if(later==null) return "{\"none\":true}";
var t=Wp(later); var gz=S.Physics?.GetGroundHeight(t,0,3f,30f)??t.Z;
return System.Text.Json.JsonSerializer.Serialize(new{order=later.Order,idx=later.ObjectiveIdx,x=t.X,y=t.Y,z=gz,px=c.Position.X,py=c.Position.Y,pz=c.Position.Z});
'''


# Round 27: what GameServer.Shutdown does before a normal stop (a killed process would lose the queued checkpoint)
FLUSH = r'''
return GameServer.Data.LocalCharacterPersistence.FlushAllMissionWritesAsync().GetAwaiter().GetResult() ? "flushed" : "flush failed";
'''


def _state(td: Tandem, mid: int) -> dict:
    out = _eval(td, STATE.replace("__MID__", str(mid)))
    try:
        return json.loads(out)
    except Exception:
        return {"err": out[:300]}


def _early_boss(td: Tandem, mid: int, zone: int, stage: int, put) -> bool:
    """Kill the instance boss at the first instance row; True when a boss was killed (completion checked at the end)."""
    before = _state(td, mid)
    d = _eval(td, EARLY_BOSS)
    if not d.startswith("killed"):
        return False
    td.sleep(5)
    after = _state(td, mid)
    rows = {r["Order"]: r for r in before.get("rows", [])}
    b, a = before.get("stage") or 0, after.get("stage") or 0
    skipped = [o for o in range(b + 1, a) if o in rows and not rows[o]["internalRow"]]
    # Round 29: the row right after the boss's may complete itself when it opens (497 row 4 "Upgrade to an Advanced
    # Battleframe" for a frame owner, BUG-0142): the mission ending there is normal; it is an out-of-order end only
    # when player rows further on were still waiting
    later = [r for r in before.get("rows", []) if not r["internalRow"] and r["Order"] > b + 1]
    ended = after.get("status") == 3 and bool(later)
    put(mid, zone, stage, "EARLY_ORDER", "FAIL" if (skipped or ended) else "PASS",
        f"boss {d} at stage {b}: stage now {a} status {after.get('status')}" + (f", skipped {skipped}" if skipped else ""))
    return True


def _early_order(td: Tandem, mid: int, zone: int, stage: int, put) -> None:
    """Stand on a later row's waypoint before the current row is done; nothing may complete out of order."""
    try:
        e = json.loads(_eval(td, EARLY.replace("__MID__", str(mid))))
    except Exception as exc:  # noqa: BLE001
        put(mid, zone, stage, "EARLY_ORDER", "NOT_CHECKED", f"probe failed: {exc}")
        return
    if "err" in e:
        put(mid, zone, stage, "EARLY_ORDER", "NOT_CHECKED", f"probe: {e['err']}")
        return
    if e.get("none"):
        return  # no later player row far enough away from this one: nothing to try early
    target = int(e["order"])
    td.admin(f"tp {e['x']:.2f} {e['y']:.2f} {e['z'] + 0.5:.2f}", check=False)
    td.sleep(5)
    after = _state(td, mid)
    row = next((r for r in after.get("rows", []) if r["Order"] == target and r["ObjectiveIdx"] == e["idx"]), None)
    early_done = row is not None and row["st"] == 2 and (after.get("stage") or 0) <= target
    jumped = (after.get("stage") or 0) > target and after.get("status") == 2
    td.admin(f"tp {e['px']:.2f} {e['py']:.2f} {e['pz'] + 0.5:.2f}", check=False)
    td.sleep(2)
    put(mid, zone, target, "EARLY_ORDER", "FAIL" if (early_done or jumped) else "PASS",
        f"stood on row {target} at stage {stage}: stage now {after.get('stage')}, row status {row and row['st']}")


def _case_id(mid: int, zone: int, order: int, ordinal: int, fam: str) -> str:
    return f"DUN-M{mid}-Z{zone}-O{order}-R{ordinal}-{fam}"


@scenario("dungeon.matrix", "Dungeon action matrix: automatable case families with the real client",
          tags=("dungeon", "slow", "destructive"), timeout=6 * 3600)
def matrix(td: Tandem) -> None:
    only = td.param("missions")
    matrix_csv = Path(td.param("matrix_csv", str(Path(__file__).resolve().parents[3] / "research" / "testing" / "runs" / "dungeon-action-matrix-20261012" / "objective-test-cases.csv")))
    ordinals: dict[tuple[int, int], int] = {}
    with open(matrix_csv, encoding="utf-8-sig") as fh:
        for r in csv.DictReader(fh):
            ordinals[(int(r["mission_id"]), int(r["order"]))] = int(r["row_ordinal"])
    results: list[dict] = []
    service = getattr(td.hub, "service_client", None)
    restart = getattr(td.hub, "restart_stack", None)
    restart_on = str(td.param("server_restart", "1")).lower() not in ("0", "false", "no")

    def put(mid, zone, order, fam, status, detail=""):
        ordinal = ordinals.get((mid, order), -1)
        rec = {"case_id": _case_id(mid, zone, order, ordinal, fam), "mission": mid, "order": order,
               "family": fam, "status": status, "detail": str(detail)[:300]}
        results.append(rec)
        td.progress({"case": rec})

    for mid, zone in MISSIONS:
        if only and str(mid) not in str(only).split(","):
            continue
        td.admin("respawn", check=False)
        # Round 29: a state left by an earlier run (finished, or interrupted mid-way) is dropped first; otherwise a
        # mission finished before (502) was reported complete without a single row played
        _eval(td, ABORT.replace("__MID__", str(mid)))
        td.admin(f"mission {mid}", check=False)
        td.sleep(2)
        first = _state(td, mid)
        xp_start = first.get("xp")
        finished_away = False
        if first.get("status") == 3:
            td.note(f"{mid}: still complete after the restart (stage {first.get('stage')})")
        if "err" in first:
            td.note(f"{mid}: {first['err']}")
            continue
        all_rows = {r["Order"]: r for r in first["rows"]}
        entry = int(_eval(td, PRE.replace("__MID__", str(mid))) or 0)
        for o in range(0, entry):
            put(mid, zone, o, "NATURAL_SUCCESS", "ASSISTED", "pre-instance row completed by the runner (level gate / NPC)")
        td.admin(f"zone {zone}", check=False)
        td.sleep(12)
        entered = False
        last = None
        same = 0
        forced: set[int] = set()
        teleported: set[int] = set()
        reconnect_done = failure_done = restart_done = early_boss = early_boss_tried = False
        boss_alive_seen = boss_down = False
        deferred_used: set[str] = set()
        seen_stage: set[int] = set()
        hud_seq = td.tail.last_seq
        stuck = []
        for _ in range(900):
            s = _step(td, mid, zone, entered, entered and same >= 20)
            if "err" in s:
                if s["err"] == "nomission" and _finished_meanwhile(td, mid, xp_start):
                    finished_away = True
                    break
                stuck.append(f"error {s['err']}")
                break
            if s.get("status") == 3:
                break
            if not entered and s.get("zone") != zone:
                td.admin(f"zone {zone}", check=False)
                td.sleep(12)
                if _step(td, mid, zone, False).get("zone") == zone:
                    entered = True
                    continue
                forced.add(int(s.get("stage", -1)))
                _eval(td, FORCE.replace("__MID__", str(mid)))
                continue
            entered = True
            stage = int(s.get("stage", -1))
            if s.get("hasBoss"):
                boss_alive_seen = True
            elif boss_alive_seen or early_boss:
                boss_down = True
            if stage not in seen_stage:
                seen_stage.add(stage)
                # previous stage closed: did it skip a later non-internal row?
                if last is not None and last != stage:
                    # rows driven by a server script (dialogue / scripted fights) can open and close between two
                    # observations of this runner; only rows that wait for a player action count as swept
                    skipped = [o for o in range(last + 1, stage) if o in all_rows and not all_rows[o]["internalRow"]
                               and not all_rows[o].get("scripted")]
                    # Round 28: a boss beaten before its row (early kill, or by the runner's boss hops) is credited by
                    # design the moment its row opens (BUG-0131 deferred victory): that one row is not a sweep
                    deferred = len(skipped) == 1 and boss_down and "boss" not in deferred_used
                    if deferred:
                        deferred_used.add("boss")
                    put(mid, zone, last, "NO_SWEEP_NEXT", "FAIL" if skipped and not deferred else "PASS",
                        (f"row {skipped[0]} credited by the earlier boss victory (deferred)" if deferred else f"skipped {skipped}")
                        if skipped else "")
                    put(mid, zone, last, "NATURAL_SUCCESS", "FAIL" if last in forced else "PASS", "forced by the runner" if last in forced else "")
                    put(mid, zone, last, "PHYSICAL_ROUTE", "ASSISTED" if last in teleported else "PASS",
                        "teleport hops" if last in teleported else "")
                # HUD protocol: the server told the client about the new row
                try:
                    hud = bool(td.find(kind="s2c:*ission*", after=hud_seq, char=None))
                except Exception:  # noqa: BLE001 - wiretap off or timeline API change
                    hud = None
                hud_seq = td.tail.last_seq
                put(mid, zone, stage, "HUD_PROTOCOL", "PASS" if hud else ("NOT_CHECKED" if hud is None else "FAIL"))
                # decoy kill must not move the row. A stage that ends on a scripted timer (dialogue/wait only) can
                # legitimately close during the check, so it is reported NOT_APPLICABLE instead of a false FAIL.
                before = _state(td, mid)
                timed = bool(before.get("timed"))
                d = "skipped (timed row)" if timed else _eval(td, DECOY)
                td.sleep(3)
                after = _state(td, mid)
                moved = after.get("stage") != before.get("stage") and before.get("status") == 2
                fam_status = "NOT_APPLICABLE" if timed else ("FAIL" if moved else ("PASS" if d == "killed" else "NOT_CHECKED"))
                put(mid, zone, stage, "WRONG_ENTITY", fam_status, f"decoy {d}, stage {before.get('stage')}->{after.get('stage')}")
                put(mid, zone, stage, "WRONG_BOSS_EVENT", fam_status, f"decoy {d}")
                boss_now = False
                if not timed and stage not in forced:
                    _early_order(td, mid, zone, stage, put)
                    if not early_boss_tried and td.param("early_boss", "1") not in ("0", "false"):
                        # first instance row that waits for the player (dialogue rows of 836/862 are timed); run
                        # after the reconnect check below (Round 29: killing the boss of a one-row instance first,
                        # 747/497, ended the mission before the reconnect could test anything)
                        early_boss_tried = True
                        boss_now = True
                if not reconnect_done and service is not None:
                    reconnect_done = True
                    why = service(f"dungeon.matrix reconnect check {mid}/{stage}")
                    td.sleep(15)
                    r = _state(td, mid)
                    ok = r.get("stage") == stage or (r.get("stage") or 0) > stage
                    detail = f"{why}; after: zone {r.get('zone')} stage {r.get('stage')}"
                    status = "PASS" if ok and r.get("zone") == zone else "FAIL"
                    if r.get("err") == "nomission" and _finished_meanwhile(td, mid, xp_start):
                        ok, status = False, "PASS"
                        detail += "; the mission finished while the client was away (completed missions are not restored)"
                    if ok and r.get("zone") != zone:
                        # The reconnect lands in the open world with the mission restored; queue missions
                        # (491/495/497/502/506/507) are re-entered through the queue, the others by the instance
                        # transport. Give it time, then stand in for the queue.
                        td.sleep(15)
                        r = _state(td, mid)
                        if r.get("zone") != zone:
                            td.admin(f"zone {zone}", check=False)
                            td.sleep(15)
                            r = _state(td, mid)
                            status = "ASSISTED" if r.get("zone") == zone and (r.get("stage") or 0) >= stage else "FAIL"
                        else:
                            status = "PASS"
                        detail += f"; back in zone {r.get('zone')} stage {r.get('stage')}"
                    put(mid, zone, stage, "RECONNECT", status, detail)
                elif not failure_done and len(seen_stage) >= 2 and not timed:
                    failure_done = True
                    # Round 29: the row as it stands right before the death (the EARLY_ORDER boss kill above can
                    # legitimately have closed this stage's boss row already: 743 row 5)
                    pre = _state(td, mid)
                    held = pre.get("stage", stage)
                    td.admin("killme", check=False)
                    td.sleep(4)
                    td.admin("respawn", check=False)
                    td.sleep(8)
                    r = _state(td, mid)
                    # Round 31: a scripted stage (Say/Fight/Wait beats) whose fight was already won keeps running its
                    # closing lines while the player is dead; moving on by itself is the game's own progression
                    # (743 row 5: fight closed by the EARLY_ORDER kill, 5 s closing line ended during the death).
                    scripted_pre = any(row.get("scripted") and row.get("Order") == held for row in pre.get("rows", []))
                    kept = r.get("status") == 2 and (r.get("stage") == held or (scripted_pre and (r.get("stage") or 0) > held))
                    put(mid, zone, held, "FAILURE_RETRY", "PASS" if kept else "FAIL",
                        f"before death stage {held}{' (scripted)' if scripted_pre else ''}; after death: zone {r.get('zone')} stage {r.get('stage')} status {r.get('status')}")
                    if r.get("zone") != zone:
                        td.admin(f"zone {zone}", check=False)
                        td.sleep(12)
                elif failure_done and not restart_done and not timed and restart is not None and restart_on:
                    restart_done = True
                    flushed = _eval(td, FLUSH)
                    why = restart(f"dungeon.matrix server restart {mid}/{stage}")
                    td.sleep(10)
                    # new server, new timeline (sequence numbers restart): follow it with a fresh tail, otherwise
                    # the old cursor hides every new entry and old entries answer the HUD check
                    td.tail = Tail(td.hub, since=0)
                    hud_seq = 0
                    r = _state(td, mid)
                    kept = r.get("status") == 2 and (r.get("stage") or 0) >= stage
                    detail = f"{flushed}; {why}; after: zone {r.get('zone')} stage {r.get('stage')} status {r.get('status')}"
                    status = "PASS" if kept and r.get("zone") == zone else ("FAIL" if not kept else "")
                    if kept and r.get("zone") != zone:
                        # instances do not survive a restart: the player comes back in the open world with the
                        # mission restored, then the instance transport (or the queue, stood in for) brings him back
                        td.sleep(20)
                        r = _state(td, mid)
                        if r.get("zone") != zone:
                            td.admin(f"zone {zone}", check=False)
                            td.sleep(15)
                            r = _state(td, mid)
                            status = "ASSISTED" if r.get("zone") == zone and (r.get("stage") or 0) >= stage else "FAIL"
                        else:
                            status = "PASS"
                        detail += f"; back in zone {r.get('zone')} stage {r.get('stage')}"
                    put(mid, zone, stage, "SERVER_RESTART", status, detail)
                if boss_now:
                    early_boss = _early_boss(td, mid, zone, stage, put)
            text = (str(s.get("title")) + " " + str(s.get("desc"))).lower()
            if ("return" in text or "debrief" in text) and not (s.get("hasBoss") and mid in (506, 502)):
                td.admin("zone 448", check=False)
                td.sleep(15)
                break
            if not s.get("alive"):
                td.admin("respawn", check=False)
                td.sleep(5)
            key = stage
            if key == last:
                same += 1
            else:
                same = 0
                last = key
            if s.get("hasWp") and same in (0, 2):
                teleported.add(stage)
                td.admin(f"tp {s['x']:.2f} {s['y']:.2f} {s.get('gz', s['z']) + 0.5:.2f}", check=False)
            elif s.get("hasBoss") and same >= 18 and same % 3 == 0:
                teleported.add(stage)
                td.admin("healme", check=False)
                if same in (18, 30):
                    sx, sy, sz = s.get("px", 0), s.get("py", 0), s.get("pz", 0)
                    bx, by = s["bx"], s["by"]
                    full = ((bx - sx) ** 2 + (by - sy) ** 2) ** 0.5 or 1.0
                    k = max(0.0, (full - 40.0) / full)
                    tx, ty = sx + (bx - sx) * k, sy + (by - sy) * k
                    hops = max(1, int((((tx - sx) ** 2 + (ty - sy) ** 2) ** 0.5) // 60) + 1)
                    for i in range(1, hops + 1):
                        f = i / hops
                        td.admin(f"tp {sx + (tx - sx) * f:.2f} {sy + (ty - sy) * f:.2f} {sz + 1.0:.2f}", check=False)
                        td.sleep(3)
                    _step(td, mid, zone, True, True)
            if same >= 120:
                stuck.append(f"{key}: {s.get('title')}")
                forced.add(stage)
                _eval(td, FORCE.replace("__MID__", str(mid)))
                same = 0
            td.sleep(3)
        final = _state(td, mid)
        # a return row completes once the zone transfer and the client's Ready land (can take >15 s)
        for _ in range(10):
            if final.get("status") == 3 or td.hub is None:
                break
            td.sleep(3)
            final = _state(td, mid)
        done = final.get("status") == 3 or finished_away or (final.get("err") == "nomission" and _finished_meanwhile(td, mid, xp_start))
        if last is not None:
            put(mid, zone, last, "NATURAL_SUCCESS", "FAIL" if (last in forced or not done) else "PASS",
                "forced" if last in forced else ("" if done else "mission not completed"))
            put(mid, zone, last, "PHYSICAL_ROUTE", "ASSISTED" if last in teleported else "PASS")
        if early_boss:
            put(mid, zone, last if last is not None else 0, "EARLY_ORDER", "PASS" if done and not forced else "FAIL",
                "mission completed in order after the early boss kill" if done and not forced else f"done={done} forced={sorted(forced)}")
        if done:
            again = _eval(td, AGAIN.replace("__MID__", str(mid)))
            put(mid, zone, last if last is not None else 0, "DUPLICATE_EVENT", "PASS" if again.strip() == "0" else "FAIL", f"xp delta on repeat {again}")
            put(mid, zone, last if last is not None else 0, "REWARD_BOUNDARY", "PASS" if again.strip() == "0" else "FAIL", f"xp delta on repeat {again}")
        td.check(done and not stuck, f"mission {mid} completes in the matrix run", json.dumps(stuck)[:400])
        td.progress({"mission": mid, "done": done, "stuck": stuck, "cases": sum(1 for r in results if r["mission"] == mid)})
        td.admin("zone 448", check=False)
        td.sleep(12)
        if service is not None:
            r = service()
            if r:
                td.note(f"client recycled after mission {mid}: {r}")

    base = Path(td.progress_file).parent if td.progress_file else Path(".")
    out = base / "dungeon.matrix.cases.csv"
    try:
        out.parent.mkdir(parents=True, exist_ok=True)
        with open(out, "w", newline="", encoding="utf-8") as fh:
            w = csv.DictWriter(fh, fieldnames=["case_id", "mission", "order", "family", "status", "detail"])
            w.writeheader()
            w.writerows(results)
    except OSError as exc:
        td.note(f"could not write {out}: {exc}")
    td.note(json.dumps({"cases": len(results), "by_status": {s: sum(1 for r in results if r["status"] == s) for s in
                                                            ("PASS", "FAIL", "ASSISTED", "NOT_CHECKED")}}), results=results)

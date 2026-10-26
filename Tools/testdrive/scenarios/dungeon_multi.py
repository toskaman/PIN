"""Round 29: the dungeon-matrix families that need more than one player or more than one instance, automated.
They were played by hand through the MCP in Round 28 (runs/r28_two_player_race/results.md).

WRONG_INSTANCE (one client): a mission waiting at its instance-boss row; the player goes to ANOTHER story instance and
kills that instance's boss while standing in its arena. The waiting mission must not move. Back in the mission's own
instance, its boss kill must still complete it.
TWO_PLAYER_RACE (two real clients in one squad, the second launched by the runner, needs --launch): both players in the
same party instance; (a) the boss is killed by alternating blows of the two players → each credited exactly once, a
repeated completion pays nothing; (b) a waypoint-less "reach" row checked for both players in the same tick, twice each
→ each advances exactly one row, then the next boss row is raced the same way and the mission completes once each.
TWO_PLAYER_RACE_LAG (with --launch --relay: both clients through multi-client UDP relays): the boss race again with
both players lagged (lag_ms, default 150 ms ± 20 %, lag_loss 1 %), each credited once; LAG_PROFILE checks the relay
really carried both clients with that latency.
Completion = mission status 3 (CompletedMissions is not used: the test characters finished these missions before).
Results: <run>/scenarios/dungeon.multi.cases.csv (same columns as dungeon.matrix)."""
from __future__ import annotations

import csv
import json
from pathlib import Path

from ..scenario import scenario
from ..session import Tandem
from .dungeons import _eval

WHO = r'''var S=(GameServer.IShard)Shard; GameServer.INetworkPlayer Who(string n)=>S.Clients.Values.FirstOrDefault(c=>c.CharacterEntity!=null&&c.CharacterEntity.StaticInfo.DisplayName==n);
'''

STATE = WHO + r'''
var p=Who("__WHO__"); if(p==null) return "{\"err\":\"noplayer\"}";
var m=S.Missions.GetPlayerMission(p.PlayerId,__MID__);
return System.Text.Json.JsonSerializer.Serialize(new{zone=S.ZoneId,shard=S.InstanceId,status=m==null?0:(int)m.Status,stage=m?.CurrentStageOrder??0,
  done=p.CharacterEntity.CompletedMissions.Contains(__MID__),xp=p.CharacterEntity.ProgressionXp,alive=p.CharacterEntity.Alive,
  bosses=S.Encounters.Values.OfType<GameServer.Systems.Encounters.Encounters.TitanBossEncounter>().SelectMany(t=>new[]{t.BossEntity,t.SecondaryBossEntity}).Count(b=>b!=null&&b.Alive)});
'''

# rows before the target row completed by the runner (the families test the target row, not the way to it)
ADVANCE = WHO + r'''
var p=Who("__WHO__"); if(p==null) return "noplayer"; var svc=S.Missions; var m=svc.GetPlayerMission(p.PlayerId,__MID__); if(m==null) return "nomission";
for(int g=0; g<40 && m.Status==2 && m.CurrentStageOrder<__STAGE__; g++){ var rows=m.Objectives.Values.Where(o=>o.Order==m.CurrentStageOrder&&o.Status==1).ToList(); if(rows.Count==0) break; foreach(var o in rows) svc.CompleteObjective(p,__MID__,o.ObjectiveIdx); }
return m.CurrentStageOrder.ToString();
'''

# Live bosses of this shard hit in turn by the listed players (small blows, so every player lands some) until dead.
RACE_KILL = WHO + r'''
var who=new[]{__NAMES__}.Select(Who).Where(x=>x?.CharacterEntity!=null&&x.CharacterEntity.Alive).ToList(); if(who.Count==0) return "noplayer";
var bosses=S.Encounters.Values.OfType<GameServer.Systems.Encounters.Encounters.TitanBossEncounter>().SelectMany(t=>new[]{t.BossEntity,t.SecondaryBossEntity}).Where(b=>b!=null&&b.Alive).ToList();
if(bosses.Count==0) return "noboss";
var dm=S.Damage.GetType().GetMethods().First(x=>x.Name=="ApplyDamage"&&x.GetParameters().Length==3);
int hits=0; foreach(var b in bosses) for(int i=0;i<400&&b.Alive;i++){ dm.Invoke(S.Damage,new object[]{b,5000,who[i%who.Count].CharacterEntity}); hits++; }
return bosses.All(b=>!b.Alive)?"killed "+bosses.Count+" in "+hits+" blows by "+who.Count:"alive";
'''

# Put the player next to the shard's live boss (inside its arena) and return where it stands.
NEAR_BOSS = WHO + r'''
var p=Who("__WHO__"); if(p?.CharacterEntity==null) return "{\"err\":\"noplayer\"}";
var b=S.Encounters.Values.OfType<GameServer.Systems.Encounters.Encounters.TitanBossEncounter>().Select(t=>t.BossEntity).FirstOrDefault(x=>x!=null&&x.Alive);
if(b==null) return "{\"err\":\"noboss\"}"; var t=b.Position+new System.Numerics.Vector3(8f,0f,0f); var gz=S.Physics?.GetGroundHeight(t,0,3f,30f)??t.Z;
return System.Text.Json.JsonSerializer.Serialize(new{x=t.X,y=t.Y,z=gz});
'''

# Directed reach row checked for every listed player at its anchor, all in this one call (same server tick), twice each.
REACH_RACE = WHO + r'''
var svc=S.Missions; var cdr=svc.GetType().GetMethod("CheckDirectedReach",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
var gds=typeof(GameServer.Systems.Missions.MissionService).GetMethod("GetDirectedStep",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
var who=new[]{__NAMES__}.Select(Who).Where(x=>x!=null).ToList(); if(cdr==null||gds==null) return "noapi"; if(who.Count==0) return "noplayer";
var m0=svc.GetPlayerMission(who[0].PlayerId,__MID__); var ds=gds.Invoke(null,new object[]{(uint)__MID__,(uint)m0.CurrentStageOrder});
if(ds==null||ds.GetType().GetProperty("Kind").GetValue(ds).ToString()!="Reach") return "notreach";
var ap=(System.Numerics.Vector3?)ds.GetType().GetProperty("AnchorPosition").GetValue(ds); var aw=(uint)ds.GetType().GetProperty("AnchorWaypoint").GetValue(ds);
var at=ap ?? GameServer.StaticDB.SDBInterface.GetMissionWaypointPosition(aw,S.ZoneId);
for(int k=0;k<2;k++) foreach(var p in who){ var m=svc.GetPlayerMission(p.PlayerId,__MID__); if(m!=null) cdr.Invoke(svc,new object[]{p,at,m}); }
return "checked "+who.Count;
'''

SQUAD = WHO + r'''
var a=Who("__A__"); var b=Who("__B__"); if(a?.CharacterEntity==null||b?.CharacterEntity==null) return "noplayer";
if(a.CharacterEntity.SquadId!=0&&a.CharacterEntity.SquadId==b.CharacterEntity.SquadId) return "already";
var q=S.Squads.CreateSquad(a.CharacterEntity); return S.Squads.AddMember(q,b.CharacterEntity)?"squad "+q.SquadId:"addfailed";
'''

# a state left by an earlier run (finished or interrupted mid-way): start the mission fresh
RESET = WHO + r'''
var p=Who("__WHO__"); if(p==null) return "noplayer"; var m=S.Missions.GetPlayerMission(p.PlayerId,__MID__);
if(m!=null){ S.Missions.AbortMission(p,__MID__); return "aborted at "+m.CurrentStageOrder+" status "+(int)m.Status; } return "fresh";
'''

AGAIN = WHO + r'''
var p=Who("__WHO__"); var before=p.CharacterEntity.ProgressionXp; S.Missions.CompleteMission(p,__MID__); return (p.CharacterEntity.ProgressionXp-before).ToString();
'''


def _code(snippet: str, **kw) -> str:
    for k, v in kw.items():
        snippet = snippet.replace(f"__{k.upper()}__", str(v))
    return snippet


def _names(*names: str) -> str:
    return ",".join(json.dumps(n) for n in names)


def _state(td: Tandem, who: str, mid: int) -> dict:
    out = _eval(td, _code(STATE, who=who, mid=mid))
    try:
        return json.loads(out)
    except Exception:  # noqa: BLE001
        return {"err": out[:300]}


def _spec(text: str) -> list[tuple[int, ...]]:
    """'1010:1171:4:803' -> [(1010, 1171, 4, 803)]; several separated by commas."""
    return [tuple(int(x) for x in part.split(":")) for part in str(text).split(",") if part.strip()]


def wrong_instance(td: Tandem, who: str, mid: int, zone: int, boss_stage: int, other_zone: int, put) -> None:
    td.admin("respawn", check=False)
    _eval(td, _code(RESET, who=who, mid=mid))
    td.admin(f"mission {mid}", check=False)
    td.admin(f"zone {zone}", check=False)
    td.sleep(15)
    _eval(td, _code(ADVANCE, who=who, mid=mid, stage=boss_stage))
    before = _state(td, who, mid)
    if before.get("stage") != boss_stage or before.get("zone") != zone:
        put(mid, zone, boss_stage, "WRONG_INSTANCE", "NOT_CHECKED", f"could not reach the boss row: {before}")
        return
    td.admin(f"zone {other_zone}", check=False)
    td.sleep(15)
    try:
        near = json.loads(_eval(td, _code(NEAR_BOSS, who=who)))
    except Exception as exc:  # noqa: BLE001
        near = {"err": str(exc)}
    if "err" in near:
        put(mid, zone, boss_stage, "WRONG_INSTANCE", "NOT_CHECKED", f"zone {other_zone}: {near['err']}")
    else:
        td.admin(f"tp {near['x']:.2f} {near['y']:.2f} {near['z'] + 0.5:.2f}", check=False)
        td.sleep(4)
        killed = _eval(td, _code(RACE_KILL, names=_names(who)))
        td.sleep(6)
        after = _state(td, who, mid)
        moved = after.get("stage") != boss_stage or after.get("status") != 2
        put(mid, zone, boss_stage, "WRONG_INSTANCE", "FAIL" if moved else ("PASS" if killed.startswith("killed") else "NOT_CHECKED"),
            f"boss of zone {other_zone} {killed}: {mid} stage {after.get('stage')} status {after.get('status')}")
    # back home: the mission's own boss must still complete it
    td.admin("respawn", check=False)
    td.admin(f"zone {zone}", check=False)
    td.sleep(15)
    killed = _eval(td, _code(RACE_KILL, names=_names(who)))
    final = {}
    for _ in range(20):
        td.sleep(3)
        final = _state(td, who, mid)
        if final.get("status") == 3:
            break
    ok = final.get("status") == 3
    put(mid, zone, boss_stage, "WRONG_INSTANCE", "PASS" if ok else "FAIL",
        f"own boss {killed}: status {final.get('status')} stage {final.get('stage')}")
    td.admin("zone 448", check=False)
    td.sleep(12)


def _both_done(td: Tandem, names: tuple[str, str], mid: int, tries: int = 30) -> list[dict]:
    states: list[dict] = []
    for _ in range(tries):
        states = [_state(td, n, mid) for n in names]
        if all(s.get("status") == 3 for s in states):
            break
        td.sleep(3)
    return states


def _enter_together(td: Tandem, names: tuple[str, str], mid: int, zone: int) -> str | None:
    """Both players on the mission, in one squad, in the same party instance; None when it worked, else why not."""
    for n in names:
        td.hub.admin(n, "respawn")
        _eval(td, _code(RESET, who=n, mid=mid))
        td.hub.admin(n, f"mission {mid}")
    td.sleep(2)
    for n in names:
        td.hub.admin(n, f"zone {zone}")
        td.sleep(4)
    td.sleep(15)
    st = [_state(td, n, mid) for n in names]
    if any("err" in s for s in st):
        return f"not on the same shard: {st}"
    if any(s.get("zone") != zone for s in st):
        return f"zones {[s.get('zone') for s in st]}"
    return None


def race_boss(td: Tandem, names: tuple[str, str], mid: int, zone: int, boss_stage: int, put,
              fam: str = "TWO_PLAYER_RACE") -> None:
    why = _enter_together(td, names, mid, zone)
    if why:
        put(mid, zone, boss_stage, fam, "NOT_CHECKED", why)
        return
    for n in names:
        _eval(td, _code(ADVANCE, who=n, mid=mid, stage=boss_stage))
    st = [_state(td, n, mid) for n in names]
    if any(s.get("stage") != boss_stage for s in st):
        put(mid, zone, boss_stage, fam, "NOT_CHECKED", f"boss row not reached: {[s.get('stage') for s in st]}")
        return
    killed = _eval(td, _code(RACE_KILL, names=_names(*names)))
    after = _both_done(td, names, mid)
    ok = all(s.get("status") == 3 for s in after)
    put(mid, zone, boss_stage, fam, "PASS" if ok and killed.startswith("killed") else "FAIL",
        f"boss {killed}: " + ", ".join(f"{n} status {s.get('status')} done {s.get('done')}" for n, s in zip(names, after)))
    if ok:
        deltas = [_eval(td, _code(AGAIN, who=n, mid=mid)).strip() for n in reversed(names)]
        put(mid, zone, boss_stage, "DUPLICATE_EVENT", "PASS" if all(d == "0" for d in deltas) else "FAIL",
            f"two-player repeat, xp deltas {deltas}")


def race_reach(td: Tandem, names: tuple[str, str], mid: int, zone: int, reach_stage: int, put) -> None:
    why = _enter_together(td, names, mid, zone)
    if why:
        put(mid, zone, reach_stage, "TWO_PLAYER_RACE", "NOT_CHECKED", why)
        return
    for n in names:
        _eval(td, _code(ADVANCE, who=n, mid=mid, stage=reach_stage))
    st = [_state(td, n, mid) for n in names]
    if any(s.get("stage") != reach_stage for s in st):
        put(mid, zone, reach_stage, "TWO_PLAYER_RACE", "NOT_CHECKED", f"reach row not reached: {[s.get('stage') for s in st]}")
        return
    checked = _eval(td, _code(REACH_RACE, names=_names(*names), mid=mid))
    td.sleep(2)
    st = [_state(td, n, mid) for n in names]
    stages = [s.get("stage") for s in st]
    one_row = all(s == reach_stage + 1 for s in stages)
    put(mid, zone, reach_stage, "TWO_PLAYER_RACE", "PASS" if one_row else "FAIL",
        f"reach {checked} in one tick (x2): stages {stages}, expected {reach_stage + 1} each")
    if not one_row:
        return
    # next row: the boss, raced the same way, then the scripted ending
    killed = _eval(td, _code(RACE_KILL, names=_names(*names)))
    after = _both_done(td, names, mid, tries=60)
    ok = all(s.get("status") == 3 for s in after)
    put(mid, zone, reach_stage + 1, "TWO_PLAYER_RACE", "PASS" if ok and killed.startswith("killed") else "FAIL",
        f"boss {killed}: " + ", ".join(f"{n} status {s.get('status')} stage {s.get('stage')}" for n, s in zip(names, after)))


def shared_instance_lag(td: Tandem, names: tuple[str, str], delay: float, put) -> None:
    """Both relayed clients lagged (delay ± 20 %, 1 % loss, both directions) while they race the same boss."""
    jitter, loss = delay * 0.2, float(td.param("lag_loss", 0.01))
    status = getattr(td.hub, "relay_status", None)

    def game_c2s() -> tuple[dict, int]:
        relays = status() if status else []
        game = relays[-1] if relays else {}
        return (game.get("counters") or {}).get("client_to_server", {}), len(game.get("clients") or [])

    before, _ = game_c2s()
    td.hub.set_lag(delay, jitter, loss)
    try:
        td.sleep(5)
        for mid, zone, stage in _spec(td.param("lag_race", "1010:1171:4")):
            race_boss(td, names, mid, zone, stage, put, fam="TWO_PLAYER_RACE_LAG")
        after, clients = game_c2s()
        # latency of the datagrams relayed while the lag was on only (the counters are cumulative)
        sent = (after.get("sent") or 0) - (before.get("sent") or 0)
        mean = ((after.get("latency_ms_sum") or 0) - (before.get("latency_ms_sum") or 0)) / sent if sent > 0 else 0
        c2s = dict(after, sent=sent, loss_dropped=(after.get("loss_dropped") or 0) - (before.get("loss_dropped") or 0))
        st = [_state(td, n, 0) for n in names]
        both_in = all("err" not in x for x in st)
        put(0, 0, 0, "LAG_PROFILE", "PASS" if clients >= 2 and mean >= delay * 0.5 and both_in else "FAIL",
            f"game relay: {clients} clients, c2s sent {c2s.get('sent')} mean {mean:.0f} ms max {c2s.get('latency_ms_max', 0):.0f} ms, "
            f"lost {c2s.get('loss_dropped')}; both players still on the shard: {both_in}")
    finally:
        td.hub.set_lag(0, 0, 0)


@scenario("dungeon.multi", "Dungeon matrix WRONG_INSTANCE (other instance's boss) and TWO_PLAYER_RACE (2 real clients)",
          tags=("dungeon", "slow", "destructive"), timeout=3 * 3600)
def multi(td: Tandem) -> None:
    results: list[dict] = []
    me = td.character_name or "Ares Operative"

    def put(mid, zone, order, fam, status, detail=""):
        rec = {"case_id": f"DUN-M{mid}-Z{zone}-O{order}-{fam}", "mission": mid, "order": order, "family": fam,
               "status": status, "detail": str(detail)[:300]}
        results.append(rec)
        td.progress({"case": rec})

    for mid, zone, stage, other in _spec(td.param("wrong_instance", "1010:1171:4:803")):
        wrong_instance(td, me, mid, zone, stage, other, put)

    add = getattr(td.hub, "add_client", None)
    second = str(td.param("second_character", "AresWingman"))
    if add is None:
        put(0, 0, 0, "TWO_PLAYER_RACE", "NOT_RUN", "no second client (run with --launch)")
    else:
        why = add("b", str(td.param("second_account", "testdrive2@pin.local")), str(td.param("second_password", "testdrive")), second)
        if why:
            put(0, 0, 0, "TWO_PLAYER_RACE", "NOT_RUN", f"second client: {why}")
        else:
            try:
                names = (me, second)
                sq = _eval(td, _code(SQUAD, a=me, b=second))
                td.note(f"squad: {sq}")
                for mid, zone, stage in _spec(td.param("race_boss", "1010:1171:4")):
                    race_boss(td, names, mid, zone, stage, put)
                for mid, zone, stage in _spec(td.param("race_reach", "836:1099:10")):
                    race_reach(td, names, mid, zone, stage, put)
                lag = getattr(td.hub, "set_lag", None)
                delay = float(td.param("lag_ms", 150))
                if lag is not None and lag() is not None and delay > 0:
                    shared_instance_lag(td, names, delay, put)
                elif delay > 0:
                    put(0, 0, 0, "TWO_PLAYER_RACE_LAG", "NOT_RUN", "no UDP relay (run with --launch --relay)")
                for n in names:
                    td.hub.admin(n, "zone 448")
            finally:
                stop = getattr(td.hub, "stop_client", None)
                if stop is not None:
                    stop("b")

    base = Path(td.progress_file).parent if td.progress_file else Path(".")
    out = base / "dungeon.multi.cases.csv"
    try:
        out.parent.mkdir(parents=True, exist_ok=True)
        with open(out, "w", newline="", encoding="utf-8") as fh:
            w = csv.DictWriter(fh, fieldnames=["case_id", "mission", "order", "family", "status", "detail"])
            w.writeheader()
            w.writerows(results)
    except OSError as exc:
        td.note(f"could not write {out}: {exc}")
    for r in results:
        if r["status"] in ("PASS", "FAIL"):
            td.check(r["status"] == "PASS", r["case_id"], r["detail"])
    td.note(json.dumps({"cases": len(results), "by_status": {s: sum(1 for r in results if r["status"] == s)
                                                            for s in ("PASS", "FAIL", "NOT_CHECKED", "NOT_RUN")}}), results=results)

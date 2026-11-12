"""Admin-assisted story-dungeon state-machine coverage; not a natural player walkthrough.
Round 28: a waypoint-less directed "reach" row (836 "Find the Lift") is walked to its directed anchor."""
from __future__ import annotations

import json

from ..scenario import scenario
from ..session import Tandem

STEP = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).FirstOrDefault(); if(p==null) return "{\"err\":\"noplayer\"}";
uint mid=__MID__; var svc=S.Missions; var m=svc.GetPlayerMission(p.PlayerId,mid);
if(m==null) return "{\"err\":\"nomission\"}";
var dm=S.Damage.GetType().GetMethods().First(x=>x.Name=="ApplyDamage"&&x.GetParameters().Length==3);
int killed=0; var bossIds=new HashSet<ulong>(S.Encounters.Values.OfType<GameServer.Systems.Encounters.Encounters.TitanBossEncounter>().SelectMany(t=>new[]{t.BossEntity,t.SecondaryBossEntity}).Where(b=>b!=null).Select(b=>b.EntityId));
if(__KILL__ && S.ZoneId==__ZONE__ && p.CharacterEntity!=null && p.CharacterEntity.Alive){
 foreach(var e in S.Entities.Values.OfType<GameServer.Entities.Character.CharacterEntity>().Where(c=>!c.IsPlayerControlled&&c.Alive&&!bossIds.Contains(c.EntityId)&&System.Numerics.Vector3.Distance(c.Position,p.CharacterEntity.Position)<250f&&!(new uint[]{0,1,4,9,15}).Contains(c.HostilityInfo.FactionId)).Take(40).ToList()){ for(int i=0;i<40&&e.Alive;i++) dm.Invoke(S.Damage,new object[]{e,50000,p.CharacterEntity}); killed++; }
}
if(p.CharacterEntity!=null && !p.CharacterEntity.Alive){ }
var boss=S.Encounters.Values.OfType<GameServer.Systems.Encounters.Encounters.TitanBossEncounter>().Select(t=>t.BossEntity).FirstOrDefault(b=>b!=null&&b.Alive);
if(__BOSS__ && boss!=null && p.CharacterEntity!=null && p.CharacterEntity.Alive && System.Numerics.Vector3.Distance(boss.Position,p.CharacterEntity.Position)<120f){ foreach(var t in S.Encounters.Values.OfType<GameServer.Systems.Encounters.Encounters.TitanBossEncounter>()) foreach(var b in new[]{t.BossEntity,t.SecondaryBossEntity}) for(int i=0;i<60&&b!=null&&b.Alive;i++) dm.Invoke(S.Damage,new object[]{b,50000,p.CharacterEntity}); }
var rows=m.Objectives.Values.Where(o=>o.Order==m.CurrentStageOrder).ToList();
var wp=rows.Where(o=>o.WaypointId>0).Select(o=>GameServer.StaticDB.SDBInterface.GetMissionWaypointPosition(o.WaypointId,S.ZoneId)).FirstOrDefault();
bool hasWp=rows.Any(o=>o.WaypointId>0);
if(!hasWp){ var ds=typeof(GameServer.Systems.Missions.MissionService).GetMethod("GetDirectedStep",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)?.Invoke(null,new object[]{mid,(uint)m.CurrentStageOrder});
 if(ds!=null&&ds.GetType().GetProperty("Kind").GetValue(ds).ToString()=="Reach"){ var ap=(System.Numerics.Vector3?)ds.GetType().GetProperty("AnchorPosition").GetValue(ds); var aw=(uint)ds.GetType().GetProperty("AnchorWaypoint").GetValue(ds);
  if(ap.HasValue){wp=ap.Value;hasWp=true;} else if(aw>0){wp=GameServer.StaticDB.SDBInterface.GetMissionWaypointPosition(aw,S.ZoneId);hasWp=wp!=System.Numerics.Vector3.Zero;} } }
var gz=S.Physics?.GetGroundHeight(wp,0,3f,30f)??wp.Z; var bgz=boss!=null?(S.Physics?.GetGroundHeight(boss.Position,0,3f,30f)??boss.Position.Z):0f;
return System.Text.Json.JsonSerializer.Serialize(new{gz,bgz,zone=S.ZoneId,status=(int)m.Status,stage=m.CurrentStageOrder,title=string.Join(" / ",rows.Select(o=>o.Title)),desc=string.Join(" / ",rows.Select(o=>o.Description)),hasWp,x=wp.X,y=wp.Y,z=wp.Z,killed,bx=boss?.Position.X??0,by=boss?.Position.Y??0,bz=boss?.Position.Z??0,hasBoss=boss!=null,px=p.CharacterEntity?.Position.X??0,py=p.CharacterEntity?.Position.Y??0,pz=p.CharacterEntity?.Position.Z??0,alive=p.CharacterEntity?.Alive??false,done=p.CharacterEntity?.CompletedMissions.Contains(mid)??false});
'''

PRE = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).FirstOrDefault();
if(p==null) return "{\"err\":\"noplayer\"}";
var svc=S.Missions; var m=svc.GetPlayerMission(p.PlayerId,__MID__);
if(m==null) return "{\"err\":\"nomission\"}";
var entry=typeof(GameServer.Systems.Missions.MissionService).GetMethod("IsBoundDungeonEntry",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
if(entry==null) return "{\"err\":\"entrycheckunavailable\"}";
for(int g=0; g<30 && m.Status==2; g++){ var rows=m.Objectives.Values.Where(o=>o.Order==m.CurrentStageOrder&&o.Status==1).ToList(); if(rows.Count==0||rows.Any(o=>(bool)entry.Invoke(null,new object[]{(uint)__MID__,o}))) break; foreach(var o in rows) svc.CompleteObjective(p,__MID__,o.ObjectiveIdx); }
return m.CurrentStageOrder.ToString();
'''

FORCE = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.OrderByDescending(c=>c.ConnectedAt).FirstOrDefault();
if(p==null) return "{\"err\":\"noplayer\"}";
var svc=S.Missions; var m=svc.GetPlayerMission(p.PlayerId,__MID__);
if(m==null) return "{\"err\":\"nomission\"}";
foreach(var o in m.Objectives.Values.Where(o=>o.Order==m.CurrentStageOrder&&o.Status==1).ToList()) svc.CompleteObjective(p,__MID__,o.ObjectiveIdx);
return m.CurrentStageOrder.ToString();
'''

MISSIONS = [(815, 1100), (817, 1104), (495, 1003), (743, 1102), (751, 1117), (837, 1113), (810, 1101), (747, 1134),
            (742, 1106), (497, 1155), (861, 1154), (506, 1008), (862, 803), (491, 864), (863, 1151), (502, 1007),
            (1010, 1171), (507, 833), (1045, 1181), (836, 1099), (838, 1114)]


def _eval(td: Tandem, code: str) -> str:
    r = td.hub.server_eval(code)
    return str(r.get("result", r))


def _step(td: Tandem, mid: int, zone: int, kill: bool, boss: bool = False) -> dict:
    out = _eval(td, STEP.replace("__MID__", str(mid)).replace("__ZONE__", str(zone)).replace("__KILL__", "true" if kill else "false").replace("__BOSS__", "true" if boss else "false"))
    try:
        return json.loads(out)
    except Exception:
        return {"err": out[:300]}


@scenario("dungeon.walkthrough", "Admin-assisted story-dungeon progression coverage (not a natural route)", tags=("dungeon", "slow", "destructive"), timeout=7200)
def walkthrough(td: Tandem) -> None:
    only = td.param("missions")
    report = []
    for mid, zone in MISSIONS:
        if only and str(mid) not in str(only).split(","):
            continue
        td.admin("respawn", check=False)
        td.admin(f"mission {mid}", check=False)
        td.sleep(2)
        stuck = []
        td.note(f"{mid}: pre-instance stages done, entry stage {_eval(td, PRE.replace('__MID__', str(mid)))}")
        td.admin(f"zone {zone}", check=False)
        td.sleep(12)
        entered = False
        last = None
        same = 0
        for _ in range(900):
            s = _step(td, mid, zone, entered, entered and same >= 20)
            if "err" in s:
                stuck.append(f"error {s['err']}")
                break
            if s.get("status") == 3:
                break
            if not entered and s.get("zone") != zone:
                # outside the instance: try entering after each pre-instance step
                td.admin(f"zone {zone}", check=False)
                td.sleep(12)
                s2 = _step(td, mid, zone, False)
                if s2.get("zone") == zone:
                    entered = True
                    continue
                _eval(td, FORCE.replace("__MID__", str(mid)))
                continue
            entered = True
            text = (str(s.get("title")) + " " + str(s.get("desc"))).lower()
            if ("return" in text or "debrief" in text) and not (s.get("hasBoss") and mid in (506, 502)):
                td.admin("zone 448", check=False)
                td.sleep(15)
                s3 = _step(td, mid, zone, False)
                if s3.get("status") != 3:
                    stuck.append(f"{s.get('stage')}: return did not complete ({s.get('title')})")
                break
            if not s.get("alive"):
                td.admin("respawn", check=False)
                td.sleep(5)
            key = s.get("stage")
            if key == last:
                same += 1
            else:
                same = 0
                last = key
            if s.get("hasWp") and same in (0, 2):
                td.admin(f"tp {s['x']:.2f} {s['y']:.2f} {s.get('gz', s['z']) + 0.5:.2f}", check=False)
            elif s.get("hasBoss") and same >= 18 and same % 3 == 0 and same not in (18, 30):
                td.admin("healme", check=False)  # boss fight: keep the test character alive (balance is not under test)
            elif s.get("hasBoss") and same in (18, 30):
                # hop in <= 60 m steps: the client drops long teleports into chunks it has not streamed yet
                sx, sy, sz = s.get("px", 0), s.get("py", 0), s.get("pz", 0)
                bx, by = s["bx"], s["by"]
                full = ((bx - sx) ** 2 + (by - sy) ** 2) ** 0.5 or 1.0
                # stop ~40 m short of the boss (kill range is 120 m): the arena floor under the boss itself
                # rejects the teleport and the client snaps back to the spawn
                k = max(0.0, (full - 40.0) / full)
                tx, ty, tz = sx + (bx - sx) * k, sy + (by - sy) * k, sz
                dist = ((tx - sx) ** 2 + (ty - sy) ** 2) ** 0.5
                hops = max(1, int(dist // 60) + 1)
                for i in range(1, hops + 1):
                    f = i / hops
                    td.admin(f"tp {sx + (tx - sx) * f:.2f} {sy + (ty - sy) * f:.2f} {max(sz, tz) + 1.0:.2f}", check=False)
                    td.sleep(3)
                td.admin("healme", check=False)
                _step(td, mid, zone, True, True)  # engage right away: the arena boss can kill the test character in seconds
            if same >= 120:
                stuck.append(f"{key}: {s.get('title')} | {s.get('desc')}")
                _eval(td, FORCE.replace("__MID__", str(mid)))
                same = 0
                last = None
            td.sleep(3)
        final = _step(td, mid, zone, False)
        ok = final.get("status") == 3
        rec = {"mission": mid, "zone": zone, "completed": ok, "stuck_steps": stuck}
        report.append(rec)
        td.progress(rec)
        td.check(ok and not stuck, f"mission {mid} completes with admin-assisted progression", json.dumps(stuck)[:600])
        td.admin("zone 448", check=False)
        td.sleep(12)
    td.note(json.dumps(report))

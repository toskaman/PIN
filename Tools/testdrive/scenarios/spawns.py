"""Round 24b: spawn point audit. Enters every zone with a spawn POI and checks where the client really lands."""
from __future__ import annotations

import json

from ..scenario import scenario
from ..session import Tandem

POS = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.FirstOrDefault(); if(p==null||p.CharacterEntity==null) return "{}";
var z=GameServer.Test.DataUtils.GetZone(S.ZoneId); var sp=z.POIs.TryGetValue("spawn",out var v)?v:System.Numerics.Vector3.Zero;
var c=p.CharacterEntity.Position;
return System.Text.Json.JsonSerializer.Serialize(new{zone=S.ZoneId,x=c.X,y=c.Y,z=c.Z,sx=sp.X,sy=sp.Y,sz=sp.Z,alive=p.CharacterEntity.Alive});
'''

ZONES = [162, 448, 805, 844, 868, 1030, 1051, 1069, 1089, 1093, 1100, 1104, 1003, 1102, 1117, 1113, 1101, 1134, 1099,
         1106, 1114, 1155, 1154, 1008, 803, 864, 1151, 1007, 1171, 833, 1181, 1125, 1147, 1162, 1163, 1173]


def _pos(td: Tandem) -> dict:
    r = td.hub.server_eval(POS)
    try:
        return json.loads(str(r.get("result", r)))
    except Exception:
        return {}


@scenario("spawn.audit", "Every zone spawn lands the player on the floor (not under the map, not in the sky)", tags=("slow", "destructive"), timeout=3600)
def spawn_audit(td: Tandem) -> None:
    only = td.param("zones")
    report = []
    for zone in ZONES:
        if only and str(zone) not in str(only).split(","):
            continue
        td.admin(f"zone {zone}", check=False)
        td.sleep(18)
        a = _pos(td)
        td.sleep(4)
        b = _pos(td)
        if not a or not b or b.get("zone") != zone:
            rec = {"zone": zone, "verdict": "not_entered", "a": a, "b": b}
        else:
            moving = abs(b["z"] - a["z"]) > 1.0
            drop = b["sz"] - b["z"]
            far = ((b["x"] - b["sx"]) ** 2 + (b["y"] - b["sy"]) ** 2) ** 0.5 > 10
            if far and not moving:
                verdict = "ok"  # spawned at a zone outpost, not at the POI
            elif moving or drop > 60:
                verdict = "falling"  # under the map / no floor
            elif drop > 3:
                verdict = "sky"  # spawned above the floor, landed lower
            elif drop < -3:
                verdict = "pushed_up"
            else:
                verdict = "ok"
            rec = {"zone": zone, "verdict": verdict, "spawn": [b["sx"], b["sy"], b["sz"]], "landed": [round(b["x"], 2), round(b["y"], 2), round(b["z"], 2)], "drop": round(drop, 2)}
        report.append(rec)
        td.progress(rec)
        td.check(rec["verdict"] == "ok", f"zone {zone} spawn on floor", json.dumps(rec))
    td.admin("zone 448", check=False)
    td.note(json.dumps(report))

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

ZONES = [162, 448, 805, 844, 865, 868, 1030, 1051, 1069, 1089, 1093, 1100, 1104, 1003, 1102, 1117, 1113, 1101, 1134, 1099,
         1106, 1114, 1155, 1154, 1008, 803, 864, 1151, 1007, 1171, 833, 1181, 1125, 1147, 1162, 1163, 1173]


def _pos(td: Tandem) -> dict:
    r = td.hub.server_eval(POS)
    try:
        return json.loads(str(r.get("result", r)))
    except Exception:
        return {}


def _classify_spawn(a: dict, b: dict) -> str:
    """Classify the observed spawn trajectory and final height relative to its POI."""
    delta_z = b["z"] - a["z"]
    drop = b["sz"] - b["z"]
    far = ((b["x"] - b["sx"]) ** 2 + (b["y"] - b["sy"]) ** 2) ** 0.5 > 10

    if far and abs(delta_z) <= 1.0:
        return "ok"  # spawned at a zone outpost, not at the POI
    if delta_z < -1.0 or drop > 60:
        return "falling"  # moving down / under the map
    if drop > 3:
        return "sky"  # spawned above the floor, landed lower
    if delta_z > 1.0 or drop < -3:
        return "pushed_up"  # moving upward / settled above the POI height
    return "ok"


def _settled_near_spawn(a: dict, b: dict) -> bool:
    """Require two close samples on the registered floor before clearing a transient fall verdict."""
    if a.get("zone") is None or a.get("zone") != b.get("zone"):
        return False
    movement = ((b["x"] - a["x"]) ** 2 + (b["y"] - a["y"]) ** 2 + (b["z"] - a["z"]) ** 2) ** 0.5
    horizontal_offset = ((b["x"] - b["sx"]) ** 2 + (b["y"] - b["sy"]) ** 2) ** 0.5
    return movement <= 0.75 and horizontal_offset <= 10 and abs(b["sz"] - b["z"]) <= 1.5


@scenario("spawn.audit", "Every zone spawn lands the player on the floor (not under the map, not in the sky)", tags=("slow", "destructive"), timeout=3600)
def spawn_audit(td: Tandem) -> None:
    only = td.param("zones")
    service = getattr(td.hub, "service_client", None)
    report = []
    for zone in ZONES:
        if only and str(zone) not in str(only).split(","):
            continue
        td.admin(f"zone {zone}", check=False)
        td.sleep(18)
        a = _pos(td)
        td.sleep(4)
        b = _pos(td)
        settled = None
        final = b
        verdict = _classify_spawn(a, b) if a and b and b.get("zone") == zone else "not_entered"
        if verdict in ("falling", "pushed_up") and abs(b["sz"] - b["z"]) <= 1.5:
            td.sleep(4)
            settled = _pos(td)
            if settled and settled.get("zone") == zone:
                final = settled
                verdict = "ok" if _settled_near_spawn(b, settled) else _classify_spawn(b, settled)
            else:
                verdict = "not_entered"
        if not a or not b or b.get("zone") != zone:
            rec = {"zone": zone, "verdict": "not_entered", "a": a, "b": b}
        else:
            drop = final["sz"] - final["z"]
            rec = {"zone": zone, "verdict": verdict, "spawn": [final["sx"], final["sy"], final["sz"]], "landed": [round(final["x"], 2), round(final["y"], 2), round(final["z"], 2)], "drop": round(drop, 2)}
            if settled:
                rec["settled_delta"] = round(settled["z"] - b["z"], 2)
        report.append(rec)
        td.progress(rec)
        td.check(rec["verdict"] == "ok", f"zone {zone} spawn on floor", json.dumps(rec))
        if service is not None:
            recycled = service()
            if recycled:
                td.note(f"client recycled after spawn audit zone {zone}: {recycled}")
    td.admin("zone 448", check=False)
    td.note(json.dumps(report))

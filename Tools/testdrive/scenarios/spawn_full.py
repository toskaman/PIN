"""Round 25: every place the game puts the player for a mission, checked with the real client.

1. instance entry: each story mission's natural transport into its instance (where the client lands, 25 s later);
2. objective waypoints: every SDB waypoint row (zone resolved from the mission or its chunk), teleported 1.5 m above;
3. respawn: death + respawn inside each instance.
A point is OK when the character comes to rest within 3 m below it. Otherwise the true floor is measured by dropping from
60 m higher; the result (and the fix to apply) goes to <run>/spawn_full.json.
"""
from __future__ import annotations

import json
from pathlib import Path

from ..scenario import scenario
from ..session import Tandem
from .dungeons import MISSIONS

POS = r'''
var S=(GameServer.IShard)Shard; var p=S.Clients.Values.FirstOrDefault(); var c=p?.CharacterEntity;
if(c==null) return "{}";
return System.Text.Json.JsonSerializer.Serialize(new{zone=S.ZoneId,x=c.Position.X,y=c.Position.Y,z=c.Position.Z,alive=c.Alive});
'''

INVENTORY = str(Path(__file__).resolve().parents[3] / "_scratch" / "spawn_inventory.json")
INVENTORY2 = str(Path(__file__).resolve().parents[3] / "_scratch" / "spawn_inventory2.json")


def _pos(td: Tandem) -> dict:
    try:
        return json.loads(str(td.hub.server_eval(POS).get("result", "{}")) or "{}")
    except Exception:  # noqa: BLE001
        return {}


def _settle(td: Tandem, seconds: float = 6.0, samples: int = 3) -> list[dict]:
    td.sleep(seconds)
    out = []
    for _ in range(samples):
        out.append(_pos(td))
        td.sleep(1.5)
    return out


def _verdict(target_z: float, samples: list[dict]) -> tuple[str, float | None]:
    zs = [s.get("z") for s in samples if s.get("z") is not None]
    if len(zs) < 2:
        return "no_position", None
    moving = abs(zs[-1] - zs[0]) > 0.8
    drop = target_z - zs[-1]
    if moving:
        return "falling", zs[-1]
    if drop > 20:
        return "under_map", zs[-1]
    if drop > 3:
        return "sky", zs[-1]
    return "ok", zs[-1]


def _probe_floor(td: Tandem, x: float, y: float, z: float) -> float | None:
    """Drops the character from 60 m above (x, y) and returns where it comes to rest, or None (no floor)."""
    _admin(td, f"tp {x:.2f} {y:.2f} {z + 60:.2f}")
    samples = _settle(td, 9.0, 3)
    v, landed = _verdict(z + 60, samples)
    if v in ("falling", "no_position") or landed is None:
        return None
    return landed


def _admin(td: Tandem, cmd: str) -> None:
    """Admin command that survives a lost client: restarts it through the runner and retries once."""
    try:
        td.hub.admin(td.player, cmd)
    except Exception:  # noqa: BLE001
        service = getattr(td.hub, "service_client", None)
        if service is not None:
            service(f"client lost before '{cmd}'")
            td.sleep(5)
        try:
            td.hub.admin(td.player, cmd)
        except Exception:  # noqa: BLE001
            pass


def _check_point(td: Tandem, x: float, y: float, z: float) -> dict:
    """Teleports 1.5 m above (x, y, z); if the character does not rest within 3 m of z, measures the real floor."""
    start = _pos(td)
    if start.get("x") is not None:
        dist = ((start["x"] - x) ** 2 + (start["y"] - y) ** 2) ** 0.5
        hops = int(dist // 400)
        for i in range(1, hops + 1):  # long jumps into unstreamed chunks are refused by the client
            f = i / (hops + 1)
            _admin(td, f"tp {start['x'] + (x - start['x']) * f:.2f} {start['y'] + (y - start['y']) * f:.2f} {z + 80:.2f}")
            td.sleep(4)
    _admin(td, "healme")
    _admin(td, f"tp {x:.2f} {y:.2f} {z + 1.5:.2f}")
    samples = _settle(td, 5.0, 3)
    last = samples[-1] if samples else {}
    if last.get("x") is not None and ((last["x"] - x) ** 2 + (last["y"] - y) ** 2) ** 0.5 > 25:
        _admin(td, f"tp {x:.2f} {y:.2f} {z + 1.5:.2f}")  # snapped back: once more now that the area streamed in
        samples = _settle(td, 6.0, 3)
        last = samples[-1] if samples else {}
    zs = [s.get("z") for s in samples if s.get("z") is not None]
    moving = len(zs) >= 2 and abs(zs[-1] - zs[0]) > 0.8
    if zs and not moving and abs(zs[-1] - z) <= 3 and ((last["x"] - x) ** 2 + (last["y"] - y) ** 2) ** 0.5 <= 25:
        return {"verdict": "ok", "rest": zs[-1]}
    floor = _probe_floor(td, x, y, z)
    if floor is None:
        return {"verdict": "no_floor", "rest": zs[-1] if zs else None}
    if abs(floor - z) <= 3:
        return {"verdict": "ok_after_probe", "rest": zs[-1] if zs else None, "floor": floor}
    return {"verdict": "marker_underground" if floor > z else "marker_in_air", "floor": floor, "rest": zs[-1] if zs else None,
            "fix_z": round(floor + 0.3, 2)}


def _in_zone(td: Tandem, zone: int) -> bool:
    if _pos(td).get("zone") == zone:
        return True
    _admin(td, f"zone {zone}")
    for _ in range(12):
        td.sleep(3)
        if _pos(td).get("zone") == zone:
            td.sleep(6)
            return True
    return False


@scenario("spawn.full_audit", "Every mission spawn, objective waypoint and instance respawn is on the floor",
          tags=("slow", "destructive", "spawn"), timeout=6 * 3600)
def full_audit(td: Tandem) -> None:
    parts = str(td.param("parts", "entry,waypoints,respawn")).split(",")
    only = td.param("missions")
    report: list[dict] = []
    out = (Path(td.progress_file).parent if td.progress_file else Path(".")) / "spawn_full.json"
    service = getattr(td.hub, "service_client", None)

    def record(rec: dict) -> None:
        report.append(rec)
        td.progress(rec)
        out.write_text(json.dumps(report, indent=1), encoding="utf-8")
        if service is not None and len(report) % 15 == 0:
            r = service()
            if r:
                td.note(f"client recycled: {r}")

    if "entry" in parts:
        for mid, zone in MISSIONS:
            if only and str(mid) not in str(only).split(","):
                continue
            td.admin("zone 448", check=False)
            td.sleep(10)
            td.admin(f"mission {mid}", check=False)
            # the mission's own transport (10 s) brings the player into the instance; fall back to zone if it does not
            arrived = False
            for _ in range(15):
                td.sleep(3)
                if _pos(td).get("zone") == zone:
                    arrived = True
                    break
            if not arrived:
                _in_zone(td, zone)
            first = _pos(td)
            samples = _settle(td, 20.0, 4)
            v, landed = _verdict(first.get("z", 0) if first else 0, samples)
            rec = {"kind": "entry", "mission": mid, "zone": zone, "natural_transport": arrived, "arrived_at": first,
                   "verdict": v, "rest": samples[-1] if samples else None}
            if v != "ok" and first:
                rec["floor"] = _probe_floor(td, first["x"], first["y"], first["z"])
            record(rec)
            td.check(v == "ok", f"{mid} instance entry on the floor", json.dumps(rec)[:300])
            if "respawn" in parts and _pos(td).get("zone") == zone:
                td.admin("killme", check=False)
                td.sleep(4)
                td.admin("respawn", check=False)
                samples = _settle(td, 15.0, 4)
                last = samples[-1] if samples else {}
                v2, _ = _verdict(samples[0].get("z", 0) if samples else 0, samples)
                rec2 = {"kind": "respawn", "mission": mid, "zone": zone, "landed": last, "verdict": v2 if last.get("zone") == zone else f"left_instance:{last.get('zone')}"}
                record(rec2)
                td.check(rec2["verdict"] == "ok", f"{mid} respawn inside the instance on the floor", json.dumps(rec2)[:300])
            td.admin("mission abort", check=False)

    if "waypoints" in parts:
        rows = json.loads(Path(td.param("inventory", INVENTORY2)).read_text(encoding="utf-8"))
        if only:
            rows = [r for r in rows if str(r["m"]) in str(only).split(",")]
        # group by first candidate zone, then nearest-neighbour order so every teleport stays short
        by_zone: dict[int, list] = {}
        for r in rows:
            by_zone.setdefault(int(r["cands"][0]["zone"]), []).append(r)
        for zone in sorted(by_zone, key=lambda z: (z != 448, z != 1030, z)):
            todo = by_zone[zone]
            ordered, cur = [], None
            while todo:
                if cur is None:
                    nxt = todo[0]
                else:
                    nxt = min(todo, key=lambda r: (r["cands"][0]["x"] - cur[0]) ** 2 + (r["cands"][0]["y"] - cur[1]) ** 2)
                todo.remove(nxt)
                ordered.append(nxt)
                cur = (nxt["cands"][0]["x"], nxt["cands"][0]["y"])
            for r in ordered:
                results = []
                final = None
                for c in r["cands"]:
                    if not _in_zone(td, int(c["zone"])):
                        results.append({"zone": c["zone"], "verdict": "zone_unreachable"})
                        continue
                    res = _check_point(td, c["x"], c["y"], c["z"])
                    res["zone"] = c["zone"]
                    results.append(res)
                    if res["verdict"] in ("ok", "ok_after_probe"):
                        final = res
                        break
                final = final or (results[0] if results else {"verdict": "no_candidate"})
                rec = {"kind": "waypoint", "m": r["m"], "order": r["order"], "wp": r["wp"], "chunk": r["chunk"],
                       "title": r["title"], "verdict": final["verdict"], "zone": final.get("zone"), "tried": results}
                record(rec)
                td.check(final["verdict"] in ("ok", "ok_after_probe"),
                         f"waypoint {r['wp']} ({r['m']}/{r['order']} {str(r['title'])[:40]}) on the floor", json.dumps(rec)[:300])
    td.note(json.dumps({k: sum(1 for r in report if r.get("verdict") == k) for k in {r.get("verdict") for r in report}}))

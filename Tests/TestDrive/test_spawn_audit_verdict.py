from __future__ import annotations

import re
from pathlib import Path

from Tools.testdrive import scenarios as _scenarios  # register built-ins before importing the module
from Tools.testdrive.scenarios import spawns


def _point(z: float, spawn_z: float = 48.3, x: float = 0.0, sx: float = 0.0) -> dict[str, float]:
    return {"zone": 865, "x": x, "y": 0.0, "z": z, "sx": sx, "sy": 0.0, "sz": spawn_z}


def test_spawn_audit_does_not_call_upward_motion_a_fall():
    start = _point(52.0)
    end = _point(59.66)

    assert spawns._classify_spawn(start, end) == "pushed_up"


def test_spawn_audit_calls_downward_motion_a_fall():
    start = _point(70.0)
    end = _point(59.66)

    assert spawns._classify_spawn(start, end) == "falling"


def test_spawn_audit_distinguishes_sky_spawn_and_stable_floor_spawn():
    assert spawns._classify_spawn(_point(48.0, spawn_z=55.0), _point(48.0, spawn_z=55.0)) == "sky"
    assert spawns._classify_spawn(_point(48.0), _point(48.0)) == "ok"


def test_spawn_audit_only_accepts_transient_drop_after_a_stable_floor_sample():
    falling = _point(72.0, spawn_z=67.9)
    floor = _point(67.83, spawn_z=67.9)
    settled = _point(67.82, spawn_z=67.9)
    still_falling = _point(60.0, spawn_z=67.9)

    assert spawns._settled_near_spawn(floor, settled)
    assert not spawns._settled_near_spawn(floor, still_falling)


def test_spawn_audit_keeps_stable_outpost_spawns_valid():
    start = _point(20.0, x=25.0)
    end = _point(20.0, x=25.0)

    assert spawns._classify_spawn(start, end) == "ok"


def test_spawn_audit_covers_every_server_registered_zone_except_developer_empty_zone():
    root = Path(__file__).resolve().parents[2]
    data_utils = (root / "UdpHosts/GameServer/Test/DataUtils.cs").read_text(encoding="utf-8")
    registered = {int(zone) for zone in re.findall(r"AddZone\(zones,\s*(\d+),", data_utils)}

    assert registered - {12} <= set(spawns.ZONES)


def test_spawn_audit_coordinates_match_repeated_client_floor_measurements():
    root = Path(__file__).resolve().parents[2]
    data_utils = (root / "UdpHosts/GameServer/Test/DataUtils.cs").read_text(encoding="utf-8")

    def spawn_z(zone_id: int) -> float:
        match = re.search(
            rf'AddZone\(zones,\s*{zone_id},\s*"[^"]+",\s*\d+u,\s*new Vector3\([^,]+,\s*[^,]+,\s*([-\d.]+)f?\)',
            data_utils,
        )
        assert match, f"zone {zone_id} has no registered spawn"
        return float(match.group(1))

    assert spawn_z(865) == -35.3
    assert spawn_z(1101) == 75.5

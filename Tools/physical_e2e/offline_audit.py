"""Client-free audit of a frozen physical session's transport and dual logs."""

from __future__ import annotations

import base64
import json
from datetime import datetime
from pathlib import Path

try:
    from .smoke import assess_session
    from .trace_integrity import verify_capture
except ImportError:
    from smoke import assess_session
    from trace_integrity import verify_capture


def _packets(directory: Path, port: int) -> list[tuple[dict, bytes]]:
    files = list(directory.glob(f"udp_{port}_*.jsonl"))
    if len(files) != 1:
        raise ValueError(f"port {port}: expected one trace")
    return [(row, base64.b64decode(row["payload_base64"], validate=True))
            for row in (json.loads(line) for line in files[0].read_text(encoding="utf-8").splitlines())]


def audit_run(run_dir: Path) -> dict[str, object]:
    run_dir = Path(run_dir)
    trace_dir = run_dir / "raw_udp"
    integrity = verify_capture(trace_dir)
    errors: list[str] = list(integrity["errors"])
    result: dict[str, object] = {
        "status": "FAIL", "scope": "frozen transport/session evidence only",
        "raw_udp_integrity": integrity, "matrix_handshake": "FAIL",
        "gss_socket_continuity": "FAIL", "dual_log_session": "FAIL",
        "packet_parity": "UNVERIFIED", "historical_parity": "UNVERIFIED",
        "errors": errors, "notes": [],
    }
    if errors:
        return result

    matrix = _packets(trace_dir, 25000)
    gss = _packets(trace_dir, 25001)
    expected = ("client_to_server", "server_to_client", "client_to_server", "server_to_client")
    if len(matrix) != 4 or tuple(row["direction"] for row, _ in matrix) != expected:
        errors.append("Matrix handshake must contain ordered POKE/HEHE/KISS/HUGG")
        return result
    (poke_row, poke), (hehe_row, hehe), (kiss_row, kiss), (hugg_row, hugg) = matrix
    socket_id = hehe[8:12]
    if not (len(poke) == 12 and poke[:8] == b"\0\0\0\0POKE" and
            poke[8:10] == b"\0\x04" and int.from_bytes(poke[10:12], "big") == 47464 and
            len(hehe) == 12 and hehe[:8] == b"\0\0\0\0HEHE" and
            len(kiss) == 14 and kiss[:8] == b"\0\0\0\0KISS" and kiss[8:12] == socket_id and
            int.from_bytes(kiss[12:14], "big") == 19551 and
            len(hugg) == 12 and hugg[:8] == b"\0\0\0\0HUGG" and
            int.from_bytes(hugg[8:10], "big") == 1 and
            int.from_bytes(hugg[10:12], "big") == 25001):
        errors.append("Matrix v32/GSS v74 handshake bytes, socket ID, or GSS port disagree")
        return result
    if poke_row["remote_endpoint"] != kiss_row["remote_endpoint"]:
        errors.append("Matrix client endpoint changed during handshake")
        return result
    if not all(datetime.fromisoformat(matrix[i][0]["timestamp_utc"]) <=
               datetime.fromisoformat(matrix[i + 1][0]["timestamp_utc"]) for i in range(3)):
        errors.append("Matrix handshake timestamps are out of order")
        return result
    result["matrix_handshake"] = "PASS"
    result["socket_id"] = socket_id.hex().upper()

    if not gss or any(len(payload) < 4 or payload[:4] != socket_id or
                      row["remote_endpoint"] != poke_row["remote_endpoint"]
                      for row, payload in gss):
        errors.append("GSS datagram socket ID or endpoint differs from Matrix handshake")
        return result
    if datetime.fromisoformat(gss[0][0]["timestamp_utc"]) < datetime.fromisoformat(hugg_row["timestamp_utc"]):
        errors.append("GSS traffic predates Matrix HUGG")
        return result
    result["gss_socket_continuity"] = "PASS"

    client_log = (run_dir / "client.fresh.log").read_text(encoding="utf-8")
    server_log = (run_dir / "server.fresh.log").read_text(encoding="utf-8")
    session = assess_session(client_log, server_log)
    result["dual_log_session"] = session["session_status"]
    result["character_id"] = session["character_id"]
    result["server_entity_id"] = session["server_entity_id"]
    if session["session_status"] != "PASS":
        errors.append("Client/server zone lifecycle does not correlate")
    matrix_log = run_dir / "matrix.fresh.log"
    if matrix_log.is_file() and matrix_log.read_bytes() == (run_dir / "server.fresh.log").read_bytes():
        result["notes"].append("Frozen matrix.fresh.log duplicates server.fresh.log; use matrix.stdout.log and raw UDP")
    matrix_stdout = run_dir / "matrix.stdout.log"
    if not matrix_stdout.is_file() or not all(token in matrix_stdout.read_text(encoding="utf-8")
                                                    for token in (poke.hex().upper(), kiss.hex().upper(),
                                                                  socket_id.hex().upper())):
        errors.append("Matrix stdout does not match captured POKE/KISS/socket ID")
    result["status"] = "PASS" if not errors else "FAIL"
    return result


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run_dir", type=Path)
    args = parser.parse_args()
    report = audit_run(args.run_dir)
    print(json.dumps(report, indent=2))
    raise SystemExit(0 if report["status"] == "PASS" else 1)

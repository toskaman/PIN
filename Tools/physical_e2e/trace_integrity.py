"""Validate captured UDP bytes before any higher-level packet comparison."""

import base64
import binascii
import hashlib
import json
from pathlib import Path

PORTS = (25000, 25001)
DIRECTIONS = ("client_to_server", "server_to_client")


def verify_capture(directory: Path) -> dict[str, object]:
    directory = Path(directory)
    errors: list[str] = []
    counts: dict[str, dict[str, int]] = {}
    total = 0
    for port in PORTS:
        files = list(directory.glob(f"udp_{port}_*.jsonl"))
        port_counts = {direction: 0 for direction in DIRECTIONS}
        counts[str(port)] = port_counts
        if len(files) != 1:
            errors.append(f"port {port}: expected one trace, found {len(files)}")
            continue
        expected_sequence = 1
        with files[0].open(encoding="utf-8") as stream:
            for line_number, line in enumerate(stream, 1):
                try:
                    row = json.loads(line)
                    payload = base64.b64decode(row["payload_base64"], validate=True)
                    if row["sequence"] != expected_sequence:
                        raise ValueError("sequence gap or duplicate")
                    if row["local_port"] != port:
                        raise ValueError("wrong local port")
                    if row["direction"] not in DIRECTIONS:
                        raise ValueError("invalid direction")
                    if row["length"] != len(payload):
                        raise ValueError("byte length mismatch")
                    if row["payload_sha256"].lower() != hashlib.sha256(payload).hexdigest():
                        raise ValueError("packet hash mismatch")
                    if not row["remote_endpoint"] or not row["timestamp_utc"]:
                        raise ValueError("missing endpoint or timestamp")
                except (KeyError, TypeError, ValueError, json.JSONDecodeError, binascii.Error) as exc:
                    errors.append(f"port {port} line {line_number}: {exc}")
                    continue
                port_counts[row["direction"]] += 1
                total += 1
                expected_sequence += 1
        for direction, count in port_counts.items():
            if count == 0:
                errors.append(f"port {port}: no {direction} packets")
    return {"status": "FAIL" if errors else "PASS", "total_packets": total,
            "counts": counts, "errors": errors}

"""Exact-byte trace integrity checks before any protocol parity claim."""

import base64
import hashlib
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Tools"))
from physical_e2e.trace_integrity import verify_capture


def packet(sequence: int, port: int, direction: str, payload: bytes) -> dict:
    return {
        "sequence": sequence,
        "timestamp_utc": "2026-09-26T23:35:55+00:00",
        "local_port": port,
        "remote_endpoint": "127.0.0.1:58120",
        "direction": direction,
        "length": len(payload),
        "payload_sha256": hashlib.sha256(payload).hexdigest(),
        "payload_base64": base64.b64encode(payload).decode("ascii"),
    }


class TraceIntegrityTests(unittest.TestCase):
    def test_both_ports_and_directions_with_exact_bytes_pass(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            for port in (25000, 25001):
                rows = [packet(1, port, "client_to_server", b"\x00\xff"),
                        packet(2, port, "server_to_client", b"\x10")]
                (root / f"udp_{port}_1.jsonl").write_text(
                    "".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")
            result = verify_capture(root)
            self.assertEqual("PASS", result["status"])
            self.assertEqual(4, result["total_packets"])

    def test_tampered_payload_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            row = packet(1, 25000, "client_to_server", b"original")
            row["payload_base64"] = base64.b64encode(b"changed!").decode("ascii")
            (root / "udp_25000_1.jsonl").write_text(json.dumps(row) + "\n", encoding="utf-8")
            self.assertEqual("FAIL", verify_capture(root)["status"])


if __name__ == "__main__":
    unittest.main()

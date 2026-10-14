"""Adversarial checks against a frozen real-session trace; never starts the client."""

import base64
import hashlib
import json
import shutil
import tempfile
import unittest
from pathlib import Path

from Tools.physical_e2e.offline_audit import audit_run


RUN = Path(__file__).resolve().parents[2] / "Tools" / "physical_e2e" / "runs" / "20260926T233816Z"


@unittest.skipUnless((RUN / "report.json").is_file(), "frozen real-session trace unavailable")
class OfflineAuditTests(unittest.TestCase):
    def _copy_run(self, target: Path) -> None:
        for name in ("client.fresh.log", "server.fresh.log", "matrix.fresh.log", "matrix.stdout.log"):
            shutil.copy2(RUN / name, target / name)
        shutil.copytree(RUN / "raw_udp", target / "raw_udp")

    def _tamper_packet(self, target: Path, port: int, sequence: int, replacement: bytes) -> None:
        path = next((target / "raw_udp").glob(f"udp_{port}_*.jsonl"))
        rows = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()]
        row = next(row for row in rows if row["sequence"] == sequence)
        assert len(replacement) == row["length"]
        row["payload_base64"] = base64.b64encode(replacement).decode("ascii")
        row["payload_sha256"] = hashlib.sha256(replacement).hexdigest()
        path.write_text("\n".join(json.dumps(row) for row in rows) + "\n", encoding="utf-8")

    def test_frozen_session_has_transport_and_lifecycle_continuity(self):
        report = audit_run(RUN)
        self.assertEqual("PASS", report["status"])
        self.assertEqual("FF00FFDC", report["socket_id"])
        self.assertEqual("UNVERIFIED", report["packet_parity"])

    def test_wrong_gss_socket_id_fails_even_with_valid_trace_hash(self):
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory)
            self._copy_run(target)
            path = next((target / "raw_udp").glob("udp_25001_*.jsonl"))
            first = json.loads(path.read_text(encoding="utf-8").splitlines()[0])
            payload = base64.b64decode(first["payload_base64"])
            self._tamper_packet(target, 25001, 1, b"BAD!" + payload[4:])
            report = audit_run(target)
            self.assertEqual("PASS", report["raw_udp_integrity"]["status"])
            self.assertEqual("FAIL", report["status"])
            self.assertIn("GSS datagram socket ID", report["errors"][0])

    def test_wrong_matrix_protocol_version_fails_even_with_valid_trace_hash(self):
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory)
            self._copy_run(target)
            path = next((target / "raw_udp").glob("udp_25000_*.jsonl"))
            first = json.loads(path.read_text(encoding="utf-8").splitlines()[0])
            payload = base64.b64decode(first["payload_base64"])
            self._tamper_packet(target, 25000, 1, payload[:-1] + b"\0")
            report = audit_run(target)
            self.assertEqual("PASS", report["raw_udp_integrity"]["status"])
            self.assertEqual("FAIL", report["status"])
            self.assertIn("handshake bytes", report["errors"][0])

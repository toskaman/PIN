"""Safety and evidence tests for the physical-client smoke gate."""

import tempfile
import unittest
from pathlib import Path
import sys
import subprocess

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))

from physical_e2e.smoke import (assess_session, collect_log, fresh_slice, selection_ready,
                                snapshot_file, udp_port_in_netstat)


CHARACTER = 0x626BF09C469EC84D


class FreshEvidenceTests(unittest.TestCase):
    def test_collect_log_keeps_matrix_and_master_separate(self):
        with tempfile.TemporaryDirectory() as directory:
            log_dir = Path(directory)
            master = log_dir / "master_20260927.log"
            matrix = log_dir / "matrix_20260927.log"
            master.write_text("old server\n", encoding="utf-8")
            matrix.write_text("old matrix\n", encoding="utf-8")
            before = {path: snapshot_file(path) for path in (master, matrix)}
            with master.open("a", encoding="utf-8") as handle:
                handle.write("new server\n")
            with matrix.open("a", encoding="utf-8") as handle:
                handle.write("new matrix\n")
            from unittest.mock import patch
            with patch("physical_e2e.smoke.LOG_DIR", log_dir):
                self.assertEqual("new server\n", collect_log("master_*.log", before, 0))
                self.assertEqual("new matrix\n", collect_log("matrix_*.log", before, 0))

    def test_stale_existing_log_is_not_reused(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "console.log"
            path.write_text("Sending EnterZoneAck\n", encoding="utf-8")
            before = snapshot_file(path)
            self.assertEqual("", fresh_slice(path, before, before.mtime_ns + 1))

    def test_only_appended_log_bytes_are_read(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "master.log"
            path.write_text("[PlayerInit][Character=1] Client ready received\n", encoding="utf-8")
            before = snapshot_file(path)
            with path.open("a", encoding="utf-8") as handle:
                handle.write("[PlayerInit][Character=2] Client ready received\n")
            self.assertEqual("[PlayerInit][Character=2] Client ready received\n",
                             fresh_slice(path, before, before.mtime_ns))

    def test_replaced_log_is_read_from_start_when_newer(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "console.log"
            path.write_text("stale entry\n" * 20, encoding="utf-8")
            before = snapshot_file(path)
            path.write_text("fresh entry\n", encoding="utf-8")
            self.assertEqual("fresh entry\n", fresh_slice(path, before, before.mtime_ns))

    def test_udp_port_scan_detects_existing_bind(self):
        output = "  UDP    0.0.0.0:25000       *:*      1234\n  UDP    [::]:25001       *:*      5678\n"
        self.assertTrue(udp_port_in_netstat(output, 25000))
        self.assertTrue(udp_port_in_netstat(output, 25001))
        self.assertFalse(udp_port_in_netstat(output, 25002))


class SessionEvidenceTests(unittest.TestCase):
    @unittest.skipUnless(sys.platform == "win32", "Windows input helper")
    def test_enter_world_rejects_non_client_pid(self):
        helper = Path(__file__).resolve().parents[2] / "Tools" / "physical_e2e" / "enter_world.ps1"
        result = subprocess.run(
            ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
             str(helper), "-ProcessId", "2147483647"],
            capture_output=True, text=True, timeout=20,
        )
        self.assertNotEqual(0, result.returncode)
        self.assertIn("Target PID does not identify a running FirefallClient.exe",
                      result.stdout + result.stderr)

    def test_selection_click_waits_for_character_and_zone_http(self):
        characters = "GET http://localhost:4402/api/v2/characters/list completed in 42 ms with status 200"
        zones = "POST http://localhost:4402/api/v1/server/list completed in 19 ms with status 200"
        self.assertFalse(selection_ready(characters))
        self.assertTrue(selection_ready(characters + "\n" + zones))
        self.assertFalse(selection_ready(characters + "\n" + zones.replace("status 200", "status 500")))

    def test_version_advertising_is_not_packet_parity_or_session(self):
        client = "Serving client production/prod version 1962: GSS protocol V74, Matrix protocol V32\n"
        server = client
        report = assess_session(client, server)
        self.assertEqual("FAIL", report["session_status"])
        self.assertEqual("UNVERIFIED", report["packet_parity"])

    def test_stale_ack_without_current_client_zone_fails(self):
        client = "Sending EnterZoneAck\n"
        server = f"[PlayerInit][Character={CHARACTER}] Client ready received\n"
        self.assertEqual("FAIL", assess_session(client, server)["session_status"])

    def test_ready_for_different_character_fails(self):
        client = (f"Querying Oracle at 'http://localhost:4402' with character 0x{CHARACTER:x}\n"
                  "EnterZone \"New Eden\": zone 448, instance abc, match 0\n"
                  "Sending EnterZoneAck\n")
        server = "[PlayerInit][Character=1] Client ready received\n"
        self.assertEqual("FAIL", assess_session(client, server)["session_status"])

    def test_same_character_zone_ack_and_ready_pass_smoke_only(self):
        client = (f"Querying Oracle at 'http://localhost:4402' with character 0x{CHARACTER:x}\n"
                  "Matrix connection initiated to localhost (127.0.0.1:25000)\n"
                  "EnterZone \"New Eden\": zone 448, instance abc, match 0\n"
                  "Sending EnterZoneAck\n")
        entity_id = CHARACTER & 0xffffffffffffff00
        server = (f"[PlayerInit][Character={entity_id}] EnterZoneAck received\n"
                  f"[PlayerInit][Character={entity_id}] Client ready received; movement unlocked\n")
        report = assess_session(client, server)
        self.assertEqual("PASS", report["session_status"])
        self.assertEqual("UNVERIFIED", report["packet_parity"])
        self.assertEqual(str(CHARACTER), report["character_id"])
        self.assertEqual(str(entity_id), report["server_entity_id"])

    def test_prior_client_session_cannot_lend_ack_to_later_session(self):
        client = (f"Querying Oracle at 'http://localhost:4402' with character 0x{CHARACTER:x}\n"
                  "EnterZone \"New Eden\": zone 448, instance old, match 0\n"
                  "Sending EnterZoneAck\n"
                  "Querying Oracle at 'http://localhost:4402' with character 0x1\n"
                  "EnterZone \"New Eden\": zone 448, instance new, match 0\n")
        server = (f"[PlayerInit][Character={CHARACTER}] Client ready received\n"
                  "[PlayerInit][Character=1] Client ready received\n")
        self.assertEqual("FAIL", assess_session(client, server)["session_status"])


if __name__ == "__main__":
    unittest.main()

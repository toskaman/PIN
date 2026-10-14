"""Physical-client smoke gate. See README.md for scope and use."""

from __future__ import annotations

import hashlib
import argparse
import csv
import fnmatch
import io
import json
import os
import re
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path

if __package__:
    from .trace_integrity import verify_capture
else:
    from trace_integrity import verify_capture


@dataclass(frozen=True)
class FileSnapshot:
    size: int
    mtime_ns: int
    prefix_sha256: str
    prefix_length: int


def snapshot_file(path: Path) -> FileSnapshot | None:
    """Capture enough identity to reject unchanged or rotated old log content."""
    path = Path(path)
    if not path.is_file():
        return None
    stat = path.stat()
    with path.open("rb") as handle:
        prefix = handle.read(4096)
    return FileSnapshot(stat.st_size, stat.st_mtime_ns,
                        hashlib.sha256(prefix).hexdigest(), len(prefix))


def fresh_slice(path: Path, baseline: FileSnapshot | None, started_ns: int) -> str:
    """Read only bytes written after run start; reject untouched old files."""
    path = Path(path)
    if not path.is_file():
        return ""
    stat = path.stat()
    if stat.st_mtime_ns < started_ns:
        return ""
    offset = 0
    if baseline is not None:
        with path.open("rb") as handle:
            current_prefix = hashlib.sha256(handle.read(baseline.prefix_length)).hexdigest()
        same_prefix = current_prefix == baseline.prefix_sha256
        if (stat.st_size == baseline.size and stat.st_mtime_ns <= baseline.mtime_ns
                and same_prefix):
            return ""
        if stat.st_size >= baseline.size and same_prefix:
            offset = baseline.size
    with path.open("rb") as handle:
        handle.seek(offset)
        return handle.read().decode("utf-8", errors="replace").replace("\r\n", "\n")


ORACLE = re.compile(r"Querying Oracle .*?character 0x([0-9a-fA-F]+)")
ENTER_ZONE = re.compile(r"EnterZone .*?zone (\d+),")
SERVER_ACK = re.compile(r"\[PlayerInit\]\[Character=(\d+)\] EnterZoneAck received")
SERVER_READY = re.compile(r"\[PlayerInit\]\[Character=(\d+)\] Client ready received")


def assess_session(client_log: str, server_log: str) -> dict[str, object]:
    """Require one fresh, ordered client zone-448 and matching server lifecycle."""
    result: dict[str, object] = {
        "session_status": "FAIL",
        "packet_parity": "UNVERIFIED",
        "character_id": None,
        "server_entity_id": None,
        "checks": {
            "client_oracle": False,
            "client_matrix": False,
            "client_enter_zone_448": False,
            "client_enter_zone_ack": False,
            "server_enter_zone_ack": False,
            "server_ready": False,
        },
    }
    client_lines = client_log.splitlines()
    oracle_positions = [(index, match.group(1)) for index, line in enumerate(client_lines)
                        if (match := ORACLE.search(line))]
    if not oracle_positions:
        return result
    start, character_hex = oracle_positions[-1]
    character_id = str(int(character_hex, 16))
    # NetworkPlayer masks the low byte of the client CharacterGuid for its
    # server-side CharacterId/entity ID (NetworkPlayer.cs:74-76).
    server_entity_id = str(int(character_hex, 16) & 0xffffffffffffff00)
    result["character_id"] = character_id
    result["server_entity_id"] = server_entity_id
    checks = result["checks"]
    checks["client_oracle"] = True
    zone_seen = False
    for line in client_lines[start + 1:]:
        if "Matrix connection initiated to localhost" in line:
            checks["client_matrix"] = True
        zone = ENTER_ZONE.search(line)
        if zone:
            zone_seen = zone.group(1) == "448"
            if zone_seen:
                checks["client_enter_zone_448"] = True
        if "Sending EnterZoneAck" in line and zone_seen:
            checks["client_enter_zone_ack"] = True
            break
    for line in server_log.splitlines():
        ack = SERVER_ACK.search(line)
        if ack and ack.group(1) == server_entity_id:
            checks["server_enter_zone_ack"] = True
        ready = SERVER_READY.search(line)
        if ready and ready.group(1) == server_entity_id and checks["server_enter_zone_ack"]:
            checks["server_ready"] = True
            break
    if all(checks.values()):
        result["session_status"] = "PASS"
    return result


def selection_ready(client_log: str) -> bool:
    """Only inject selection input after both character and zone HTTP calls succeed."""
    return (bool(re.search(r"GET .*?/api/v2/characters/list completed .*?status 200", client_log))
            and bool(re.search(r"POST .*?/api/v1/server/list completed .*?status 200", client_log)))


ROOT = Path(__file__).resolve().parents[2]
CLIENT_EXE = Path(r"E:\SteamLibrary\steamapps\common\Firefall\system\bin\FirefallClient.exe")
SDB = Path(r"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2")
CLIENT_LOG = Path.home() / "AppData" / "Local" / "Red 5 Studios" / "Firefall" / "console.log"
SERVERS = (
    ("webhost", ROOT / "WebHosts" / "WebHostManager" / "bin" / "Release" / "net9.0" / "WebHostManager.exe"),
    ("matrix", ROOT / "UdpHosts" / "MatrixServer" / "bin" / "Release" / "net9.0" / "MatrixServer.exe"),
    ("gameserver", ROOT / "UdpHosts" / "GameServer" / "bin" / "Release" / "net9.0" / "GameServer.exe"),
)
PROCESS_NAMES = {"FirefallClient.exe", "WebHostManager.exe", "MatrixServer.exe", "GameServer.exe"}
LOG_DIR = ROOT / "logs"


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def existing_processes() -> list[dict[str, str]]:
    """Fail closed when another client/server owns a target process name."""
    if os.name != "nt":
        raise RuntimeError("Physical client runner requires Windows")
    completed = subprocess.run(["tasklist", "/FO", "CSV", "/NH"], capture_output=True,
                               text=True, check=True, timeout=10)
    result = []
    for row in csv.reader(io.StringIO(completed.stdout)):
        if len(row) >= 2 and row[0].casefold() in {name.casefold() for name in PROCESS_NAMES}:
            result.append({"name": row[0], "pid": row[1]})
    return result


def port_free(port: int, udp: bool = False) -> bool:
    if udp:
        scan = subprocess.run(["netstat", "-ano", "-p", "UDP"], capture_output=True,
                              text=True, errors="replace", check=True, timeout=10)
        if udp_port_in_netstat(scan.stdout, port):
            return False
    kind = socket.SOCK_DGRAM if udp else socket.SOCK_STREAM
    with socket.socket(socket.AF_INET, kind) as sock:
        try:
            sock.bind(("127.0.0.1", port))
        except OSError:
            return False
    return True


def udp_port_in_netstat(output: str, port: int) -> bool:
    """Use Windows socket table because UDP bind succeeds despite another owner."""
    for line in output.splitlines():
        fields = line.split()
        if len(fields) >= 2 and fields[0].upper() == "UDP":
            match = re.search(r":(\d+)$", fields[1])
            if match and int(match.group(1)) == port:
                return True
    return False


def preflight() -> dict[str, object]:
    files = {"client_exe": CLIENT_EXE, "clientdb_sd2": SDB,
             **{name + "_exe": path for name, path in SERVERS}}
    findings: dict[str, object] = {"status": "READY", "files": {}, "issues": [],
                                  "existing_processes": [], "ports_free": {}}
    for label, path in files.items():
        item = {"path": str(path), "exists": path.is_file()}
        if path.is_file():
            item["size_bytes"] = path.stat().st_size
            item["sha256"] = sha256(path)
        else:
            findings["issues"].append(f"Missing {label}: {path}")
        findings["files"][label] = item
    if SDB.is_file() and SDB.stat().st_size < 30_000_000:
        findings["issues"].append("clientdb.sd2 is below 30 MB; reject likely placeholder")
    try:
        findings["existing_processes"] = existing_processes()
        if findings["existing_processes"]:
            findings["issues"].append("Existing Firefall client/server process detected")
        for port, udp in ((4400, False), (4402, False), (25000, True), (25001, True)):
            available = port_free(port, udp)
            findings["ports_free"][str(port)] = available
            if not available:
                findings["issues"].append(f"Port {port} already bound")
    except (OSError, RuntimeError, subprocess.SubprocessError) as exc:
        findings["issues"].append(f"Process/port inspection failed: {exc}")
    if findings["issues"]:
        findings["status"] = "BLOCKED"
    return findings


def snapshot_logs() -> dict[Path, FileSnapshot | None]:
    paths = list(LOG_DIR.glob("master_*.log")) + list(LOG_DIR.glob("matrix_*.log"))
    paths.append(CLIENT_LOG)
    return {path: snapshot_file(path) for path in paths}


def collect_log(pattern: str, before: dict[Path, FileSnapshot | None], started_ns: int) -> str:
    paths = sorted(path for path in set(before) | set(LOG_DIR.glob(pattern))
                   if fnmatch.fnmatchcase(path.name, pattern))
    return "".join(fresh_slice(path, before.get(path), started_ns) for path in paths
                   if path.name != "console.log")


def http_healthy() -> bool:
    try:
        with urllib.request.urlopen(
                "http://127.0.0.1:4400/check?environment=prod&build=1962", timeout=2) as response:
            return response.status == 200
    except (OSError, urllib.error.URLError):
        return False


def wait_for(predicate, process: subprocess.Popen[bytes], seconds: float) -> bool:
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        if process.poll() is not None:
            return False
        if predicate():
            return True
        time.sleep(0.5)
    return False


def log_anomalies(client: str, server: str, matrix: str) -> list[dict[str, object]]:
    found = []
    patterns = {
        "client": re.compile(r"\b(?:WARN|ERROR|FATAL|EXCEPTION)\b", re.IGNORECASE),
        "server": re.compile(r"\[(?:WRN|ERR|FTL)\]|\b(?:ERROR|FATAL|EXCEPTION)\b", re.IGNORECASE),
        "matrix": re.compile(r"\[(?:WRN|ERR|FTL)\]|\b(?:ERROR|FATAL|EXCEPTION)\b", re.IGNORECASE),
    }
    for source, log in (("client", client), ("server", server), ("matrix", matrix)):
        for number, line in enumerate(log.splitlines(), start=1):
            if patterns[source].search(line):
                found.append({"source": source, "line": number, "text": line[:500]})
    return found


def stop_owned(processes: list[subprocess.Popen[bytes]]) -> None:
    """Stop only PIDs launched by this invocation, in reverse dependency order."""
    for process in reversed(processes):
        if process.poll() is None:
            subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"],
                           capture_output=True, timeout=15, check=False)
            try:
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=5)


def capture_client_window(client: subprocess.Popen[bytes] | None,
                          artifact_dir: Path,
                          filename: str = "client_window.png") -> tuple[str | None, str | None]:
    if client is None or client.poll() is not None:
        return None, "Client process is no longer running"
    output = artifact_dir / filename
    command = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
               str(Path(__file__).with_name("capture_window.ps1")),
               "-ProcessId", str(client.pid), "-OutputPath", str(output)]
    try:
        completed = subprocess.run(command, capture_output=True, text=True, timeout=20,
                                   creationflags=subprocess.CREATE_NO_WINDOW)
    except (OSError, subprocess.SubprocessError) as exc:
        return None, str(exc)
    if completed.returncode != 0 or not output.is_file():
        return None, (completed.stderr or completed.stdout or "Capture helper failed").strip()[:500]
    return str(output), None


def click_enter_world(client: subprocess.Popen[bytes]) -> tuple[bool, str]:
    """Send one real mouse input only to owned, foreground Firefall window."""
    command = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
               str(Path(__file__).with_name("enter_world.ps1")), "-ProcessId", str(client.pid)]
    try:
        completed = subprocess.run(command, capture_output=True, text=True, timeout=20,
                                   creationflags=subprocess.CREATE_NO_WINDOW)
    except (OSError, subprocess.SubprocessError) as exc:
        return False, str(exc)
    return (completed.returncode == 0,
            (completed.stdout if completed.returncode == 0 else completed.stderr).strip()[:500])


def run_smoke(artifact_dir: Path, timeout_seconds: float,
              click_selection: bool = False) -> dict[str, object]:
    artifact_dir.mkdir(parents=True, exist_ok=False)
    checks = preflight()
    report: dict[str, object] = {
        "schema_version": 1,
        "run_started_utc": datetime.now(timezone.utc).isoformat(),
        "run_finished_utc": None,
        "smoke_status": "BLOCKED" if checks["status"] == "BLOCKED" else "FAIL",
        "certification_status": "UNVERIFIED",
        "preflight": checks,
        "session": None,
        "packet_parity": "UNVERIFIED",
        "packet_parity_reason": "No fresh raw bidirectional Matrix/GSS packet trace captured and decoded",
        "raw_udp_integrity": None,
        "clean_logs_status": "UNVERIFIED",
        "anomalies": [],
        "processes": [],
        "evidence_paths": {},
        "failure_reason": None,
        "ui_action": {"requested": click_selection, "status": "NOT_ATTEMPTED"},
    }
    if checks["status"] == "BLOCKED":
        report["failure_reason"] = "Preflight blocked runtime launch"
        return report
    before = snapshot_logs()
    started_ns = time.time_ns()
    owned: list[subprocess.Popen[bytes]] = []
    client_process: subprocess.Popen[bytes] | None = None
    output_handles = []
    raw_trace_dir = artifact_dir / "raw_udp"
    server_environment = os.environ.copy()
    server_environment["PIN_E2E_TRACE_DIR"] = str(raw_trace_dir)
    try:
        for name, exe in SERVERS:
            output_path = artifact_dir / f"{name}.stdout.log"
            output = output_path.open("wb")
            output_handles.append(output)
            process = subprocess.Popen([str(exe)], cwd=str(ROOT), env=server_environment, stdout=output,
                                       stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL)
            owned.append(process)
            report["processes"].append({"name": name, "pid": process.pid, "exe": str(exe)})
            report["evidence_paths"][f"{name}_stdout"] = str(output_path)
            if name == "webhost":
                ready = wait_for(http_healthy, process, min(timeout_seconds, 45))
            elif name == "matrix":
                ready = wait_for(lambda: "Listening on 0.0.0.0:25000" in
                                 collect_log("matrix_*.log", before, started_ns), process, 15)
            else:
                ready = wait_for(lambda: "Server is ready to accept connections." in
                                 collect_log("master_*.log", before, started_ns),
                                 process, min(timeout_seconds, 90))
            if not ready:
                report["failure_reason"] = f"{name} did not become ready before timeout or exited"
                break
        else:
            client_output_path = artifact_dir / "client.stdout.log"
            client_output = client_output_path.open("wb")
            output_handles.append(client_output)
            process = subprocess.Popen([str(CLIENT_EXE), "--host", "127.0.0.1", "-queue", "Open World"],
                                       cwd=str(CLIENT_EXE.parents[2]), stdout=client_output,
                                       stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL)
            client_process = process
            owned.append(process)
            report["processes"].append({"name": "client", "pid": process.pid, "exe": str(CLIENT_EXE)})
            report["evidence_paths"]["client_stdout"] = str(client_output_path)
            click_attempted = False

            def client_ready() -> bool:
                nonlocal click_attempted
                client_tail = fresh_slice(CLIENT_LOG, before.get(CLIENT_LOG), started_ns)
                server_tail = collect_log("master_*.log", before, started_ns)
                if assess_session(client_tail, server_tail)["session_status"] == "PASS":
                    return True
                if (click_selection and not click_attempted and
                        "Querying Oracle" not in client_tail and selection_ready(client_tail)):
                    click_attempted = True
                    time.sleep(2)
                    screenshot, error = capture_client_window(process, artifact_dir,
                                                              "client_before_input.png")
                    if screenshot:
                        report["evidence_paths"]["client_before_input"] = screenshot
                    else:
                        report["ui_action"]["screenshot_error"] = error
                    clicked, detail = click_enter_world(process)
                    report["ui_action"].update({"status": "SENT" if clicked else "FAILED",
                                                "detail": detail})
                    time.sleep(1)
                    screenshot, error = capture_client_window(process, artifact_dir,
                                                              "client_after_input.png")
                    if screenshot:
                        report["evidence_paths"]["client_after_input"] = screenshot
                    else:
                        report["ui_action"]["after_screenshot_error"] = error
                return False

            if not wait_for(client_ready, process, timeout_seconds):
                report["failure_reason"] = "Physical client did not reach same-character zone-448 ready state"
    except (OSError, subprocess.SubprocessError) as exc:
        report["failure_reason"] = f"Runtime launch error: {exc}"
    finally:
        if client_process is not None and client_process.poll() is None:
            screenshot, screenshot_error = capture_client_window(client_process, artifact_dir)
            if screenshot:
                report["evidence_paths"]["client_window"] = screenshot
            else:
                report["screenshot_error"] = screenshot_error
        stop_owned(owned)
        for handle in output_handles:
            handle.close()
        # Processes must be gone before freezing log and packet evidence.
        client_tail = fresh_slice(CLIENT_LOG, before.get(CLIENT_LOG), started_ns)
        server_tail = collect_log("master_*.log", before, started_ns)
        matrix_tail = collect_log("matrix_*.log", before, started_ns)
        for name, tail in (("client", client_tail), ("server", server_tail), ("matrix", matrix_tail)):
            path = artifact_dir / f"{name}.fresh.log"
            path.write_text(tail, encoding="utf-8")
            report["evidence_paths"][f"{name}_fresh"] = str(path)
        report["session"] = assess_session(client_tail, server_tail)
        raw_traces = sorted(raw_trace_dir.glob("udp_*.jsonl"))
        for trace in raw_traces:
            report["evidence_paths"][f"raw_udp_{trace.name}"] = str(trace)
        report["raw_udp_integrity"] = verify_capture(raw_trace_dir)
        if report["raw_udp_integrity"]["status"] == "PASS":
            report["packet_parity_reason"] = (
                "Server socket bytes captured; independent client capture and decoded causal join pending")
        report["anomalies"] = log_anomalies(client_tail, server_tail, matrix_tail)
        report["clean_logs_status"] = ("UNVERIFIED" if not client_tail or not server_tail
                                       else "FAIL" if report["anomalies"] else "PASS")
        if (report["session"]["session_status"] == "PASS" and
                report["clean_logs_status"] == "PASS" and
                report["raw_udp_integrity"]["status"] == "PASS"):
            report["smoke_status"] = "PASS"
        report["run_finished_utc"] = datetime.now(timezone.utc).isoformat()
    return report


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Real FirefallClient.exe zone-448 smoke gate")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("preflight", help="Read-only binary and collision checks")
    run_parser = commands.add_parser("run", help="Launch owned servers and physical client")
    run_parser.add_argument("--artifact-dir", type=Path)
    run_parser.add_argument("--timeout-seconds", type=float, default=120)
    run_parser.add_argument("--click-enter-world", action="store_true",
                            help="Opt in to one verified foreground SendInput click at character selection")
    report_parser = commands.add_parser("report", help="Display prior JSON result")
    report_parser.add_argument("path", type=Path)
    args = parser.parse_args(argv)
    if args.command == "preflight":
        result = preflight()
        print(json.dumps(result, indent=2))
        return 0 if result["status"] == "READY" else 2
    if args.command == "report":
        result = json.loads(args.path.read_text(encoding="utf-8"))
        print(json.dumps({key: result.get(key) for key in
                          ("smoke_status", "certification_status", "session", "packet_parity", "clean_logs_status",
                           "failure_reason", "evidence_paths")}, indent=2))
        return 0 if result["smoke_status"] == "PASS" else 1
    if args.timeout_seconds <= 0 or args.timeout_seconds > 600:
        parser.error("--timeout-seconds must be > 0 and <= 600")
    directory = args.artifact_dir or (Path(__file__).parent / "runs" /
                                      datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ"))
    result = run_smoke(directory, args.timeout_seconds, args.click_enter_world)
    path = directory / "report.json"
    path.write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(str(path))
    return 0 if result["smoke_status"] == "PASS" else 1


if __name__ == "__main__":
    sys.exit(main())

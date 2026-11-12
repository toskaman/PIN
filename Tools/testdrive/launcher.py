"""Starts the PIN servers with the TestDrive hub enabled and the real FirefallClient.exe with the agent switched on.

Only processes started here are stopped here. Windows only for the client (FirefallClient.exe); the servers
start wherever their published executables exist. Use ``--attach`` to drive an already running stack instead.
"""
from __future__ import annotations

import os
import secrets
import subprocess
import sys
import time
import urllib.error
import urllib.request
from dataclasses import dataclass, field
from pathlib import Path
from typing import Callable

from .hub import Hub
from .resources import cpu_percent_of_machine

CLIENT_CANDIDATES = (
    r"E:\SteamLibrary\steamapps\common\Firefall",
    r"D:\SteamLibrary\steamapps\common\Firefall",
    r"C:\SteamLibrary\steamapps\common\Firefall",
    r"C:\Program Files (x86)\Steam\steamapps\common\Firefall",
    r"C:\Program Files\Steam\steamapps\common\Firefall",
)
AGENT_MARKER = Path("system/gui/lib/lib_PINTestDrive.lua")
SERVERS = (
    ("webhost", Path("WebHosts/WebHostManager"), "WebHostManager"),
    ("matrix", Path("UdpHosts/MatrixServer"), "MatrixServer"),
    ("gameserver", Path("UdpHosts/GameServer"), "GameServer"),
)


class LaunchError(RuntimeError):
    pass


def find_firefall(explicit: str | os.PathLike | None = None) -> Path | None:
    """Explicit path, then PIN_FIREFALL_DIR, then the usual Steam libraries."""
    for candidate in [explicit, os.environ.get("PIN_FIREFALL_DIR"), *CLIENT_CANDIDATES]:
        if not candidate:
            continue
        path = Path(candidate)
        if path.name.lower() == "firefallclient.exe":
            path = path.parents[2]
        if (path / "system" / "bin" / "FirefallClient.exe").is_file():
            return path
    return None


def agent_installed(firefall: Path) -> bool:
    return (firefall / AGENT_MARKER).is_file()


def server_exe(root: Path, rel: Path, name: str, config: str = "auto") -> Path | None:
    suffix = ".exe" if os.name == "nt" else ""
    configs = ("Release", "Debug") if config == "auto" else (config,)
    for cfg in configs:
        exe = root / rel / "bin" / cfg / "net10.0" / (name + suffix)
        if not exe.is_file():
            exe = root / rel / "bin" / cfg / "net9.0" / (name + suffix)
        if exe.is_file():
            return exe
        dll = exe.with_suffix(".dll")
        if dll.is_file() and os.name != "nt":
            return dll
    return None


def http_ok(url: str, timeout: float = 2.0) -> bool:
    try:
        with urllib.request.urlopen(url, timeout=timeout) as response:
            return response.status == 200
    except (OSError, urllib.error.URLError):
        return False


@dataclass
class Stack:
    root: Path
    port: int = 4499
    token: str = field(default_factory=lambda: secrets.token_hex(16))
    config: str = "auto"
    wiretap: bool = True
    firefall: Path | None = None
    client_args: tuple[str, ...] = ()
    client_background: bool = field(default=False, kw_only=True)
    queue: str | None = "Open World"
    host: str = "127.0.0.1"
    artifacts: Path | None = None
    log: Callable[[str], None] = print
    extra_env: dict[str, str] = field(default_factory=dict)  # Round 29: e.g. PIN_PUBLIC_*_PORT for the lag relay
    processes: list[tuple[str, subprocess.Popen]] = field(default_factory=list)
    _handles: list = field(default_factory=list)
    _cpu_samples: dict[int, tuple[float, float]] = field(default_factory=dict)

    @property
    def hub(self) -> Hub:
        return Hub(f"http://127.0.0.1:{self.port}/testdrive/v1", self.token)

    def _env(self) -> dict[str, str]:
        env = os.environ.copy()
        for key in list(env):
            if key.upper().startswith("PIN_TESTDRIVE"):
                del env[key]
        env.update({
            "PIN_TESTDRIVE_ENABLE": "1",
            "PIN_TESTDRIVE_TOKEN": self.token,
            "PIN_TESTDRIVE_PORT": str(self.port),
            "PIN_TESTDRIVE_BIND": "127.0.0.1",
            "PIN_TESTDRIVE_WIRETAP": "true" if self.wiretap else "false",
        })
        # Debug logging of every aptitude command stalls the shard (client "CONNECTION PROBLEMS"); keep Information
        # unless the caller chose a level.
        env.setdefault("PIN_LOG_LEVEL", "Information")
        env.update(self.extra_env)
        return env

    def _spawn(self, name: str, argv: list[str], cwd: Path, env: dict[str, str] | None = None) -> subprocess.Popen:
        stdout = subprocess.DEVNULL
        if self.artifacts:
            self.artifacts.mkdir(parents=True, exist_ok=True)
            # Round 27: after a server restart the new process gets its own log (the first one is kept)
            restarts = getattr(self, "server_restarts", 0)
            server_log = f"{name}.stdout.log" if not restarts else f"{name}.restart{restarts}.stdout.log"
            log_name = self.client_log_name if name == "client" else server_log
            handle = (self.artifacts / log_name).open("wb")
            self._handles.append(handle)
            stdout = handle
        flags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
        startup = {}
        if self.client_background and os.name == "nt" and (name == "client" or name.startswith("client-")):
            # Request a nonactivating initial window; the application may override this later.
            # Keep rendering available: minimizing a legacy client can suspend its Lua agent.
            info = subprocess.STARTUPINFO()
            info.dwFlags |= subprocess.STARTF_USESHOWWINDOW
            info.wShowWindow = 4  # SW_SHOWNOACTIVATE; no focus or input calls.
            startup["startupinfo"] = info
        process = subprocess.Popen(argv, cwd=str(cwd), env=env, stdout=stdout, stderr=subprocess.STDOUT,
                                   stdin=subprocess.DEVNULL, creationflags=flags, **startup)
        self.processes.append((name, process))
        self.log(f"started {name} (pid {process.pid})")
        return process

    # ------------------------------------------------------------------ servers
    def start_servers(self, timeout: float = 120.0) -> Hub:
        hub = self.hub
        if hub.alive():
            raise LaunchError(f"something already answers on TestDrive port {self.port}; stop it or use --attach")
        env = self._env()
        for name, rel, exe_name in SERVERS:
            exe = server_exe(self.root, rel, exe_name, self.config)
            if exe is None:
                raise LaunchError(f"{exe_name} is not built ({self.root / rel}/bin/<Release|Debug>/net10.0); "
                                  f"run: dotnet build {rel}/{exe_name}.csproj -c Release")
            argv = [str(exe)] if exe.suffix != ".dll" else ["dotnet", str(exe)]
            process = self._spawn(name, argv, exe.parent, env)
            if name == "webhost":
                ready = self._wait(lambda: http_ok("http://127.0.0.1:4400/check?environment=prod&build=1962"), process, 60)
            elif name == "matrix":
                ready = self._wait(lambda: True, process, 3)
            else:
                ready = hub.wait_alive(timeout, process=process)
            if not ready:
                raise LaunchError(f"{name} did not become ready (exited or timed out)")
        self.log(f"TestDrive hub ready at {hub.url}")
        return hub

    @staticmethod
    def _wait(predicate: Callable[[], bool], process: subprocess.Popen, seconds: float) -> bool:
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            if process.poll() is not None:
                return False
            if predicate():
                return True
            time.sleep(0.5)
        return process.poll() is None

    # ------------------------------------------------------------------ client
    def client_argv(self, firefall: Path, account: str | None = None, password: str | None = None,
                    character: str | None = None) -> list[str]:
        # Native GlobalArgs parses one --key=value token, not separate key/value arguments.
        argv = [str(firefall / "system" / "bin" / "FirefallClient.exe"), f"--host={self.host}"]
        if self.queue:
            argv += [f"--queue={self.queue}"]
        # Quick login (AccountLogin.lua "quickstate"): without it the client waits on the login screen unless the
        # player once ticked "remember password" (2026-10-04 run). Local open-mode test server: these are test
        # values (PIN_TESTDRIVE_ACCOUNT / PIN_TESTDRIVE_PASS override them), never a real account.
        if account is not None or not any(a.startswith("--account=") for a in self.client_args):
            account = account or os.environ.get("PIN_TESTDRIVE_ACCOUNT", "testdrive@pin.local")
            password = password or os.environ.get("PIN_TESTDRIVE_PASS", "testdrive")
            argv += [f"--account={account}", f"--pass={password}"]
        # Every client of one install shares the remembered last character: multi-client runs must name theirs
        # (ZoneSelection.lua honours --character=<name|guid> since 2026-10-06).
        if character:
            argv += [f"--character={character}"]
        argv += [f"--testdrive=http://127.0.0.1:{self.port}", f"--testdrive_token={self.token}"]
        argv += [a for a in self.client_args if account is None or not a.startswith(("--account=", "--pass="))]
        return argv

    def start_client(self) -> subprocess.Popen:
        if os.name != "nt":
            raise LaunchError("FirefallClient.exe can only be started on Windows; use --attach elsewhere")
        firefall = find_firefall(self.firefall)
        if firefall is None:
            raise LaunchError("Firefall installation not found (pass --firefall <dir> or set PIN_FIREFALL_DIR)")
        if not agent_installed(firefall):
            raise LaunchError(f"TestDrive client agent not installed in {firefall}; run "
                              "client_testdrive/Install-TestDrive.ps1 -FirefallPath <dir> (test installs only)")
        return self._spawn("client", self.client_argv(firefall), firefall)

    def start_extra_client(self, label: str, account: str, password: str, character: str) -> subprocess.Popen:
        """A further real client on its own test account and character (multiplayer QA). Its process is named
        ``client-<label>``; the primary client keeps the name ``client`` (restart/crash handling unchanged)."""
        if os.name != "nt":
            raise LaunchError("FirefallClient.exe can only be started on Windows")
        firefall = find_firefall(self.firefall)
        if firefall is None or not agent_installed(firefall):
            raise LaunchError("Firefall installation with the TestDrive agent not found")
        name = f"client-{label}"
        if any(n == name and p.poll() is None for n, p in self.processes):
            raise LaunchError(f"{name} is already running")
        return self._spawn(name, self.client_argv(firefall, account, password, character), firefall)

    def stop_extra_client(self, label: str) -> bool:
        """Round 29: stops ``client-<label>`` (started by start_extra_client); True when one was running."""
        name = f"client-{label}"
        stopped = False
        for n, process in [(n, p) for n, p in self.processes if n == name]:
            if process.poll() is None:
                process.kill()
                stopped = True
            try:
                process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                pass
        self.processes = [(n, p) for n, p in self.processes if n != name]
        return stopped

    def client_failure(self) -> str | None:
        """Why the client we launched is gone (exit code + last error lines of its log), or None while it runs."""
        for name, process in self.processes:
            if name != "client" or process.poll() is None:
                continue
            reason = f"FirefallClient.exe exited (code {process.returncode})"
            log = self.artifacts / self.client_log_name if self.artifacts else None
            if log and log.is_file():
                lines = log.read_text(encoding="utf-8", errors="replace").splitlines()
                errors = [l.strip() for l in lines if " ERROR " in l or "assert" in l.lower()][-3:]
                if errors:
                    reason += ": " + " | ".join(errors)
            return reason
        return None

    def client_memory_mb(self) -> float | None:
        """Private memory of the running client in MB (Windows; None elsewhere or when unknown). The client is a
        32-bit process: past ~3.5 GB it dies without a message (the 2026-10-03 release run died at ~2.5 GB
        working set after 27 minutes of teleports and spawns)."""
        if os.name != "nt":
            return None
        process = next((p for n, p in self.processes if n == "client" and p.poll() is None), None)
        if process is None:
            return None
        try:
            import ctypes
            from ctypes import wintypes

            class Counters(ctypes.Structure):
                _fields_ = [("cb", wintypes.DWORD), ("PageFaultCount", wintypes.DWORD),
                            ("PeakWorkingSetSize", ctypes.c_size_t), ("WorkingSetSize", ctypes.c_size_t),
                            ("QuotaPeakPagedPoolUsage", ctypes.c_size_t), ("QuotaPagedPoolUsage", ctypes.c_size_t),
                            ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t), ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
                            ("PagefileUsage", ctypes.c_size_t), ("PeakPagefileUsage", ctypes.c_size_t),
                            ("PrivateUsage", ctypes.c_size_t)]
            kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
            psapi = ctypes.WinDLL("psapi", use_last_error=True)
            handle = kernel32.OpenProcess(0x1000 | 0x0010, False, process.pid)  # QUERY_LIMITED_INFORMATION | VM_READ
            if not handle:
                return None
            try:
                counters = Counters()
                counters.cb = ctypes.sizeof(Counters)
                if not psapi.GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb):
                    return None
                return counters.PrivateUsage / (1024 * 1024)
            finally:
                kernel32.CloseHandle(handle)
        except (OSError, AttributeError, ValueError):
            return None

    @staticmethod
    def _process_cpu_seconds(pid: int) -> float | None:
        if os.name != "nt":
            return None
        try:
            import ctypes
            from ctypes import wintypes

            kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
            kernel32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
            kernel32.OpenProcess.restype = wintypes.HANDLE
            kernel32.GetProcessTimes.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.FILETIME),
                                                 ctypes.POINTER(wintypes.FILETIME), ctypes.POINTER(wintypes.FILETIME),
                                                 ctypes.POINTER(wintypes.FILETIME)]
            kernel32.GetProcessTimes.restype = wintypes.BOOL
            kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
            kernel32.CloseHandle.restype = wintypes.BOOL
            handle = kernel32.OpenProcess(0x0400, False, pid)  # PROCESS_QUERY_INFORMATION
            if not handle:
                return None
            try:
                created, exited, kernel, user = (wintypes.FILETIME() for _ in range(4))
                if not kernel32.GetProcessTimes(handle, ctypes.byref(created), ctypes.byref(exited),
                                                ctypes.byref(kernel), ctypes.byref(user)):
                    return None

                def ticks(value) -> int:
                    return (value.dwHighDateTime << 32) | value.dwLowDateTime

                return (ticks(kernel) + ticks(user)) / 10_000_000
            finally:
                kernel32.CloseHandle(handle)
        except (OSError, AttributeError, ValueError):
            return None

    def client_cpu_percent(self) -> float | None:
        """Sample the running client as a percentage of all logical-CPU capacity."""
        if os.name != "nt":
            return None
        process = next((p for name, p in self.processes if name == "client" and p.poll() is None), None)
        if process is None:
            self._cpu_samples.clear()
            return None

        cpu_seconds = self._process_cpu_seconds(process.pid)
        now = time.monotonic()
        previous = self._cpu_samples.get(process.pid)
        self._cpu_samples = {process.pid: (now, cpu_seconds)} if cpu_seconds is not None else {}
        if cpu_seconds is None or previous is None:
            return None
        return cpu_percent_of_machine(cpu_seconds - previous[1], now - previous[0], os.cpu_count() or 1)

    def client_vitals(self) -> dict[str, float | None]:
        """FPS and memory the client prints in its own window title ("Firefall (v1.7.1962) - fps=19.9[19.9, 20.0],
        mem=1286/1943MB"), plus the process private memory. Values are None when unknown. An unfocused client is
        throttled to ~20 fps; a frozen one stops updating its title or drops to a few fps."""
        out: dict[str, float | None] = {"fps": None, "title_mem_mb": None, "private_mb": self.client_memory_mb()}
        if os.name != "nt":
            return out
        try:
            import re
            from .game_capture import _find_windows
            for _hwnd, title, _rect in _find_windows("FirefallClient.exe"):
                m = re.search(r"fps=([0-9.]+)", title)
                if m:
                    out["fps"] = float(m.group(1))
                    mm = re.search(r"mem=([0-9]+)/", title)
                    out["title_mem_mb"] = float(mm.group(1)) if mm else None
                    break
        except Exception:  # noqa: BLE001 - vitals are best effort
            pass
        return out

    def restart_client(self) -> subprocess.Popen:
        """Relaunches a dead, hung or recycled client and lets the run go on. The previous client's log stays where
        it is (Windows keeps it locked a moment after the kill, so it is never renamed): the old one is
        ``client.stdout.log`` and later ones ``client.<N>.stdout.log``; ``last_client_log`` names the one that ended."""
        old = [(n, p) for n, p in self.processes if n == "client"]
        self.processes = [(n, p) for n, p in self.processes if n != "client"]
        self.crashes = getattr(self, "crashes", 0) + 1
        for _name, process in old:
            if process.poll() is None:
                process.kill()
            try:
                process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                pass
        self.last_client_log = self.client_log_name
        if self.artifacts:
            current = (self.artifacts / self.client_log_name).resolve()
            for handle in list(self._handles):
                try:
                    same = Path(handle.name).resolve() == current
                except (OSError, TypeError):
                    same = False
                if same:
                    handle.close()
                    self._handles.remove(handle)
        self.client_log_name = f"client.{self.crashes}.stdout.log"
        return self.start_client()

    def restart_servers(self, timeout: float = 120.0) -> Hub:
        """Round 27 (dungeon matrix SERVER_RESTART): stops the client and every server, starts the servers again on
        the same TestDrive port/token (the Hub object stays valid) and relaunches the client. Mission checkpoints
        must be flushed by the caller first: terminate() is a hard kill on Windows, like a crash."""
        for name, process in reversed(self.processes):
            if process.poll() is None:
                self.log(f"stopping {name} (pid {process.pid}) for a server restart")
                process.kill()
        for _name, process in self.processes:
            try:
                process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                pass
        self.processes.clear()
        for handle in self._handles:
            try:
                handle.close()
            except OSError:
                pass
        self._handles.clear()
        self.server_restarts = getattr(self, "server_restarts", 0) + 1
        self.crashes = getattr(self, "crashes", 0) + 1
        self.client_log_name = f"client.{self.crashes}.stdout.log"
        deadline = time.monotonic() + 30
        while self.hub.alive() and time.monotonic() < deadline:
            time.sleep(0.5)
        hub = self.start_servers(timeout)
        self.start_client()
        return hub

    @property
    def client_log_name(self) -> str:
        return getattr(self, "_client_log_name", "client.stdout.log")

    @client_log_name.setter
    def client_log_name(self, value: str) -> None:
        self._client_log_name = value

    # ------------------------------------------------------------------ teardown
    def stop(self, grace: float = 10.0) -> None:
        for name, process in reversed(self.processes):
            if process.poll() is None:
                self.log(f"stopping {name} (pid {process.pid})")
                process.terminate()
        deadline = time.monotonic() + grace
        for name, process in reversed(self.processes):
            try:
                process.wait(timeout=max(0.1, deadline - time.monotonic()))
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=5)
        self.processes.clear()
        for handle in self._handles:
            try:
                handle.close()
            except OSError:
                pass
        self._handles.clear()

    def __enter__(self) -> "Stack":
        return self

    def __exit__(self, *exc) -> None:
        self.stop()


def default_root() -> Path:
    here = Path(__file__).resolve()
    for parent in here.parents:
        if (parent / "UdpHosts").is_dir() and (parent / "Tools").is_dir():
            return parent
    return Path.cwd()


if __name__ == "__main__":  # pragma: no cover
    print(find_firefall(sys.argv[1] if len(sys.argv) > 1 else None))

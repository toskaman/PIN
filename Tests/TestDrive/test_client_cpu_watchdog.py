"""Resource guard used by long headless TestDrive runs."""
from __future__ import annotations

from pathlib import Path
from types import SimpleNamespace

try:
    from Tools.testdrive.resources import CpuLoadGuard, cpu_percent_of_machine
except ImportError:
    CpuLoadGuard = None
    cpu_percent_of_machine = None

from Tools.testdrive import launcher
from Tools.testdrive.__main__ import build_parser


def test_cpu_load_is_normalized_to_total_machine_capacity():
    assert cpu_percent_of_machine is not None
    assert cpu_percent_of_machine(3.2, 2.0, 8) == 20.0
    assert cpu_percent_of_machine(16.0, 2.0, 8) == 100.0


def test_cpu_guard_restarts_only_after_sustained_high_load():
    assert CpuLoadGuard is not None
    guard = CpuLoadGuard(threshold_percent=80.0, sustained_seconds=60.0)
    assert guard.observe(90.0, now=0.0) is False
    assert guard.observe(90.0, now=30.0) is False
    assert guard.observe(90.0, now=60.0) is True
    assert guard.observe(90.0, now=61.0) is False
    assert guard.observe(30.0, now=70.0) is False
    assert guard.observe(90.0, now=100.0) is False
    assert guard.observe(90.0, now=160.0) is True


def test_unknown_cpu_sample_resets_sustained_window():
    assert CpuLoadGuard is not None
    guard = CpuLoadGuard(threshold_percent=80.0, sustained_seconds=60.0)
    assert guard.observe(90.0, now=0.0) is False
    assert guard.observe(None, now=50.0) is False
    assert guard.observe(90.0, now=60.0) is False
    assert guard.observe(90.0, now=120.0) is True


def test_launcher_samples_process_cpu_as_machine_capacity(monkeypatch):
    stack = launcher.Stack(Path("."))
    client = SimpleNamespace(pid=123, poll=lambda: None)
    stack.processes.append(("client", client))
    cpu_times = iter((10.0, 14.0))
    wall_times = iter((20.0, 22.0))
    monkeypatch.setattr(stack, "_process_cpu_seconds", lambda pid: next(cpu_times))
    monkeypatch.setattr(launcher, "os", SimpleNamespace(name="nt", cpu_count=lambda: 4))
    monkeypatch.setattr(launcher, "time", SimpleNamespace(monotonic=lambda: next(wall_times)))

    assert stack.client_cpu_percent() is None
    assert stack.client_cpu_percent() == 50.0


def test_cli_defaults_restart_at_the_recorded_cpu_and_memory_limits():
    args = build_parser().parse_args(["run", "spawn.audit"])
    assert args.client_memory_mb == 2200
    assert args.client_cpu_percent == 80.0
    assert args.client_cpu_seconds == 60.0

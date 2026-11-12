"""Opt-in launch must request no activation without input or focus manipulation."""
from pathlib import Path
from types import SimpleNamespace

import pytest

from Tools.testdrive import launcher
from Tools.testdrive.__main__ import build_parser


class StartupInfo:
    def __init__(self):
        self.dwFlags = 0
        self.wShowWindow = 0


@pytest.mark.parametrize("name", ["client", "client-two"])
def test_background_client_requests_nonactivating_initial_show(monkeypatch, name):
    calls = []
    stack = launcher.Stack(Path("."), client_background=True, log=lambda _: None)
    monkeypatch.setattr(launcher, "os", SimpleNamespace(name="nt"))
    monkeypatch.setattr(launcher.subprocess, "STARTUPINFO", StartupInfo, raising=False)
    monkeypatch.setattr(launcher.subprocess, "STARTF_USESHOWWINDOW", 1, raising=False)
    monkeypatch.setattr(launcher.subprocess, "Popen", lambda *a, **kw: calls.append(kw) or SimpleNamespace(pid=123))
    stack._spawn(name, ["FirefallClient.exe"], Path("."))
    startup = calls[0]["startupinfo"]
    assert startup.dwFlags & 1
    assert startup.wShowWindow == 4  # SW_SHOWNOACTIVATE, not a focus/restore call


def test_default_client_launch_remains_unchanged(monkeypatch):
    calls = []
    stack = launcher.Stack(Path("."), log=lambda _: None)
    monkeypatch.setattr(launcher.subprocess, "Popen", lambda *a, **kw: calls.append(kw) or SimpleNamespace(pid=123))
    stack._spawn("client", ["FirefallClient.exe"], Path("."))
    assert "startupinfo" not in calls[0]


def test_background_request_is_windows_only(monkeypatch):
    calls = []
    stack = launcher.Stack(Path("."), client_background=True, log=lambda _: None)
    monkeypatch.setattr(launcher, "os", SimpleNamespace(name="posix"))
    monkeypatch.setattr(launcher.subprocess, "Popen", lambda *a, **kw: calls.append(kw) or SimpleNamespace(pid=123))
    stack._spawn("client", ["FirefallClient.exe"], Path("."))
    assert "startupinfo" not in calls[0]


def test_background_cli_flag_is_opt_in():
    parser = build_parser()
    assert not parser.parse_args(["run", "release.server_fire"]).client_background
    assert parser.parse_args(["run", "--client-background", "release.server_fire"]).client_background


def test_existing_positional_queue_argument_remains_compatible():
    stack = launcher.Stack(Path("."), 4498, "fixture-token", "Release", False, None, (), "Original Queue")
    assert stack.queue == "Original Queue"
    assert stack.client_background is False

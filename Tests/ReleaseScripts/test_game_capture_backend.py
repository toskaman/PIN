from types import SimpleNamespace

import pytest

from Tools.testdrive import game_capture as capture


class DesktopAPI:
    def __init__(self, foreground=99, covering=99, origin=(10, 20)):
        self.foreground, self.covering, self.origin = foreground, covering, origin

    def GetForegroundWindow(self):
        return self.foreground

    def IsIconic(self, hwnd):
        return False

    def ClientToScreen(self, hwnd, point):
        point._obj.x, point._obj.y = self.origin
        return True

    def GetSystemMetrics(self, index):
        return {76: 0, 77: 0, 78: 1920, 79: 1080}[index]

    def WindowFromPoint(self, point):
        return self.covering

    def GetAncestor(self, hwnd, mode):
        return hwnd


def api(monkeypatch, **kwargs):
    value = DesktopAPI(**kwargs)
    monkeypatch.setattr(capture.ctypes, 'windll', SimpleNamespace(user32=value), raising=False)
    return value


def test_desktop_capture_rejects_background_target(monkeypatch):
    api(monkeypatch, foreground=42)
    with pytest.raises(RuntimeError, match='foreground'):
        capture._desktop_region(99, 800, 600)


def test_desktop_capture_rejects_offscreen_region(monkeypatch):
    api(monkeypatch, origin=(-1, 20))
    with pytest.raises(RuntimeError, match='screen'):
        capture._desktop_region(99, 800, 600)


def test_desktop_capture_rejects_visible_overlay(monkeypatch):
    api(monkeypatch, covering=42)
    with pytest.raises(RuntimeError, match='covered'):
        capture._desktop_region(99, 800, 600)


def test_desktop_capture_returns_client_region(monkeypatch):
    api(monkeypatch)
    assert capture._desktop_region(99, 800, 600) == (10, 20, 810, 620)


def test_invalid_backend_rejected_before_window_search(monkeypatch):
    monkeypatch.setattr(capture.sys, 'platform', 'win32')
    with pytest.raises(ValueError, match='backend'):
        capture.capture(backend='invented')


def test_mcp_exposes_backend_choice_and_forwards_it(monkeypatch):
    from Tools.testdrive import mcp_server

    seen = []

    def fake_capture(*args):
        seen.append(args)
        return {'backend': args[-1]}, None

    monkeypatch.setattr(capture, 'capture', fake_capture)
    mcp_server.t_game_capture({'process': 'pid:123', 'backend': 'desktop'})
    assert seen[0][0] == 'pid:123'
    assert seen[0][-1] == 'desktop'
    schema = mcp_server.TOOLS['game_capture'][1]
    assert schema['properties']['backend']['enum'] == ['printwindow', 'desktop']

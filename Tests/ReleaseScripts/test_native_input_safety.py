from types import SimpleNamespace

import pytest

from Tools.testdrive import native_input as native


@pytest.fixture
def harness(monkeypatch):
    events = []
    monkeypatch.setattr(native, 'focus', lambda process: events.append('focus') or 99)
    monkeypatch.setattr(native, '_center_cursor', lambda hwnd: None)
    monkeypatch.setattr(native, '_send', lambda *inputs: events.append(inputs))
    monkeypatch.setattr(native.time, 'sleep', lambda seconds: None)
    monkeypatch.setattr(native.ctypes, 'windll', SimpleNamespace(
        user32=SimpleNamespace(GetForegroundWindow=lambda: 99,
                               MapVirtualKeyW=lambda scan, mode: 97 if scan == 0x4F else 87)), raising=False)
    return events


@pytest.mark.parametrize('bad', [
    {'key': 'unknown'}, {'key': 'w', 'hold': -1},
    {'key': 'w', 'hold': float('inf')}, {'mouse': 'misspelled'},
    {'wait': -1}, {'look': [float('nan'), 0]},
])
def test_invalid_batch_has_no_focus_or_input_effect(harness, bad):
    with pytest.raises((ValueError, KeyError)):
        native.run([{'key': 'w'}, bad], 'pid:123')
    assert harness == []


@pytest.mark.parametrize('action', [{'key': 'w'}, {'mouse': 'left'}])
def test_interrupted_hold_releases_pressed_input(harness, monkeypatch, action):
    def interrupted(seconds):
        raise RuntimeError('hold interrupted')
    monkeypatch.setattr(native.time, 'sleep', interrupted)
    with pytest.raises(RuntimeError, match='interrupted'):
        native.run([action], 'pid:123')
    sends = [entry for entry in harness if isinstance(entry, tuple)]
    assert len(sends) == 2
    if 'key' in action:
        assert sends[-1][0].u.ki.dwFlags & native.KEYEVENTF_KEYUP
    else:
        assert sends[-1][0].u.mi.dwFlags == native.MOUSEEVENTF_LEFTUP


def test_numpad_binding_can_be_sent_as_hardware_input(harness):
    native.run([{'key': 'numpad1'}], 'pid:123')
    sends = [entry for entry in harness if isinstance(entry, tuple)]
    assert sends[0][0].u.ki.wScan == 0x4F
    assert not sends[0][0].u.ki.dwFlags & native.KEYEVENTF_EXTENDEDKEY


@pytest.mark.parametrize('accepted', [0, 1])
def test_send_rejects_zero_or_partial_os_acceptance(monkeypatch, accepted):
    monkeypatch.setattr(native.ctypes, 'windll', SimpleNamespace(
        user32=SimpleNamespace(SendInput=lambda count, values, size: accepted)), raising=False)
    with pytest.raises(RuntimeError, match='accepted'):
        native._send(native._INPUT(), native._INPUT())


def test_send_accepts_complete_os_batch(monkeypatch):
    monkeypatch.setattr(native.ctypes, 'windll', SimpleNamespace(
        user32=SimpleNamespace(SendInput=lambda count, values, size: count)), raising=False)
    native._send(native._INPUT(), native._INPUT())


def test_middle_mouse_supports_native_camera_binding(harness):
    native.run([{'mouse': 'middle'}], 'pid:123')
    sends = [entry for entry in harness if isinstance(entry, tuple)]
    assert sends[0][0].u.mi.dwFlags == 0x20
    assert sends[1][0].u.mi.dwFlags == 0x40


def test_keyboard_does_not_warp_cursor(harness, monkeypatch):
    def forbidden(hwnd):
        raise AssertionError('keyboard warped cursor')
    monkeypatch.setattr(native, '_center_cursor', forbidden)
    native.run([{'key': 'w'}], 'pid:123')


def test_already_foreground_window_requires_no_synthetic_focus_input(monkeypatch):
    monkeypatch.setattr(native.sys, 'platform', 'win32')
    monkeypatch.setattr(native, '_find_windows', lambda process: [(99, 'game', (0, 0, 800, 600))])
    monkeypatch.setattr(native.ctypes, 'windll', SimpleNamespace(
        user32=SimpleNamespace(GetForegroundWindow=lambda: 99)), raising=False)
    def forbidden(*inputs):
        raise AssertionError('foreground game received synthetic focus input')
    monkeypatch.setattr(native, '_send', forbidden)
    assert native.focus('pid:123') == 99

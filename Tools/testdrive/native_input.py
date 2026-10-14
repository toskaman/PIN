"""Native keyboard/mouse input for the real Firefall client (Windows SendInput with hardware scan codes).

The client reads DirectInput/raw input, which ignores virtual-key events; scan-code events (KEYEVENTF_SCANCODE)
and relative mouse motion go through the same path as a physical device. The window is brought to the foreground
first because the client only reads input while focused.
"""
from __future__ import annotations

import ctypes
import math
import sys
import time
from ctypes import wintypes

from .game_capture import _find_windows

KEYEVENTF_KEYUP, KEYEVENTF_SCANCODE, KEYEVENTF_EXTENDEDKEY = 0x2, 0x8, 0x1
MOUSEEVENTF_MOVE, MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP = 0x1, 0x2, 0x4
MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP = 0x8, 0x10
MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP = 0x20, 0x40
MOUSE_BUTTON_FLAGS = {"left": (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
                      "right": (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
                      "middle": (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP)}

# Set-1 scan codes (position-based: "w" is the key at the QWERTY W position, i.e. Z on AZERTY).
SCAN = {"esc": 0x01, "1": 0x02, "2": 0x03, "3": 0x04, "4": 0x05, "5": 0x06, "6": 0x07, "7": 0x08, "8": 0x09,
        "9": 0x0A, "0": 0x0B, "tab": 0x0F, "q": 0x10, "w": 0x11, "e": 0x12, "r": 0x13, "t": 0x14, "y": 0x15,
        "u": 0x16, "i": 0x17, "o": 0x18, "p": 0x19, "enter": 0x1C, "ctrl": 0x1D, "a": 0x1E, "s": 0x1F, "d": 0x20,
        "f": 0x21, "g": 0x22, "h": 0x23, "j": 0x24, "k": 0x25, "l": 0x26, "shift": 0x2A, "z": 0x2C, "x": 0x2D,
        "c": 0x2E, "v": 0x2F, "b": 0x30, "n": 0x31, "m": 0x32, "alt": 0x38, "space": 0x39, "f1": 0x3B, "f2": 0x3C,
        "f3": 0x3D, "f4": 0x3E, "f5": 0x3F, "f6": 0x40, "f7": 0x41, "f8": 0x42, "f9": 0x43, "f10": 0x44, "up": 0xE048, "down": 0xE050, "left": 0xE04B, "right": 0xE04D}


class _KI(ctypes.Structure):
    _fields_ = [("wVk", wintypes.WORD), ("wScan", wintypes.WORD), ("dwFlags", wintypes.DWORD),
                ("time", wintypes.DWORD), ("dwExtraInfo", ctypes.c_size_t)]


class _MI(ctypes.Structure):
    _fields_ = [("dx", wintypes.LONG), ("dy", wintypes.LONG), ("mouseData", wintypes.DWORD),
                ("dwFlags", wintypes.DWORD), ("time", wintypes.DWORD), ("dwExtraInfo", ctypes.c_size_t)]


class _U(ctypes.Union):
    _fields_ = [("ki", _KI), ("mi", _MI), ("pad", ctypes.c_byte * 32)]


class _INPUT(ctypes.Structure):
    _fields_ = [("type", wintypes.DWORD), ("u", _U)]


def _send(*inputs: _INPUT) -> None:
    arr = (_INPUT * len(inputs))(*inputs)
    accepted = ctypes.windll.user32.SendInput(len(inputs), arr, ctypes.sizeof(_INPUT))
    if accepted != len(inputs):
        raise RuntimeError(f"SendInput accepted {accepted}/{len(inputs)} events; verify focus and input permissions")


def _key(scan: int, up: bool) -> _INPUT:
    flags = KEYEVENTF_SCANCODE | (KEYEVENTF_KEYUP if up else 0)
    if scan > 0xFF:
        flags |= KEYEVENTF_EXTENDEDKEY
        scan &= 0xFF
    vk = ctypes.windll.user32.MapVirtualKeyW(scan | (0xE000 if flags & KEYEVENTF_EXTENDEDKEY else 0), 3)  # MAPVK_VSC_TO_VK_EX
    return _INPUT(1, _U(ki=_KI(vk, scan, flags, 0, 0)))


def _mouse(flags: int, dx: int = 0, dy: int = 0) -> _INPUT:
    return _INPUT(0, _U(mi=_MI(dx, dy, 0, flags, 0, 0)))


def focus(process: str = "FirefallClient.exe") -> int:
    if sys.platform != "win32":
        raise RuntimeError("native input needs the Windows host running the client")
    wins = _find_windows(process)
    if not wins:
        raise RuntimeError(f"no visible window for {process}")
    hwnd = max(wins, key=lambda t: t[2][2] * t[2][3])[0]
    user32 = ctypes.windll.user32
    if user32.GetForegroundWindow() == hwnd:
        return hwnd
    # Foreground lock workaround: a synthetic ALT tap lets SetForegroundWindow succeed from a background process.
    _send(_key(SCAN["alt"], False), _key(SCAN["alt"], True))
    kernel32 = ctypes.windll.kernel32
    fg = user32.GetForegroundWindow()
    fg_thread = user32.GetWindowThreadProcessId(fg, None)
    me = kernel32.GetCurrentThreadId()
    target_thread = user32.GetWindowThreadProcessId(hwnd, None)
    user32.AttachThreadInput(me, fg_thread, True)
    user32.AttachThreadInput(me, target_thread, True)
    try:
        user32.ShowWindow(hwnd, 9)
        user32.BringWindowToTop(hwnd)
        user32.SetForegroundWindow(hwnd)
        user32.SetFocus(hwnd)
        user32.SetActiveWindow(hwnd)
    finally:
        user32.AttachThreadInput(me, fg_thread, False)
        user32.AttachThreadInput(me, target_thread, False)
    time.sleep(0.3)
    if user32.GetForegroundWindow() != hwnd:
        # last resort: minimise then restore steals focus on most Windows builds
        user32.ShowWindow(hwnd, 6)
        user32.ShowWindow(hwnd, 9)
        user32.SetForegroundWindow(hwnd)
        time.sleep(0.4)
    if user32.GetForegroundWindow() != hwnd:
        raise RuntimeError("could not bring the game window to the foreground")
    return hwnd


def _center_cursor(hwnd: int) -> None:
    """Mouse buttons go to the window under the cursor, not the focused one: park the cursor at the client centre."""
    user32 = ctypes.windll.user32
    rect = wintypes.RECT()
    user32.GetClientRect(hwnd, ctypes.byref(rect))
    pt = wintypes.POINT(rect.right // 2, rect.bottom // 2)
    user32.ClientToScreen(hwnd, ctypes.byref(pt))
    user32.SetCursorPos(pt.x, pt.y)
    time.sleep(0.05)


SCAN.update({
    "numpad0": 0x52, "numpad1": 0x4F, "numpad2": 0x50, "numpad3": 0x51,
    "numpad4": 0x4B, "numpad5": 0x4C, "numpad6": 0x4D, "numpad7": 0x47,
    "numpad8": 0x48, "numpad9": 0x49, "numpad_enter": 0xE01C,
    "numpad_add": 0x4E, "numpad_subtract": 0x4A, "numpad_multiply": 0x37,
    "numpad_divide": 0xE035, "numpad_decimal": 0x53,
})


def _validate_actions(actions: list[dict]) -> None:
    if not isinstance(actions, list) or not 1 <= len(actions) <= 64:
        raise ValueError("supply 1..64 input actions")
    for action in actions:
        if not isinstance(action, dict):
            raise ValueError("input action must be an object")
        kinds = [name for name in ("wait", "key", "keys", "mouse", "click", "move_to", "look") if name in action]
        if len(kinds) != 1:
            raise ValueError("input action must have exactly one kind")
        kind = kinds[0]
        duration = float(action["wait"] if kind == "wait" else action.get("hold", 0.08))
        if not math.isfinite(duration) or not 0 <= duration <= (60 if kind == "wait" else 30):
            raise ValueError("input duration must be finite and within its bound")
        if kind in ("key", "keys"):
            names = action["keys"] if kind == "keys" else [action["key"]]
            if not isinstance(names, list) or not 1 <= len(names) <= 8:
                raise ValueError("supply 1..8 key names")
            if any(not isinstance(name, str) or name.lower() not in SCAN for name in names):
                raise ValueError("unknown key name")
        if kind == "mouse" and action["mouse"] not in MOUSE_BUTTON_FLAGS:
            raise ValueError("unsupported mouse button")
        if kind == "click" and action.get("button", "left") not in MOUSE_BUTTON_FLAGS:
            raise ValueError("unsupported click button")
        if kind in ("look", "click", "move_to"):
            pair = action[kind]
            if not isinstance(pair, (list, tuple)) or len(pair) != 2:
                raise ValueError("supply two input coordinates")
            if any(not math.isfinite(float(value)) or abs(float(value)) > 10000 for value in pair):
                raise ValueError("input coordinates must be finite and bounded")
            if kind != "look" and any(float(value) < 0 for value in pair):
                raise ValueError("client coordinates cannot be negative")


def _hold(down: list[_INPUT], up: list[_INPUT], seconds: float) -> None:
    try:
        _send(*down)
        time.sleep(seconds)
    finally:
        _send(*up)


def run(actions: list[dict], process: str = "FirefallClient.exe") -> list[str]:
    """actions: {"key": "w", "hold": 2.0} | {"keys": ["shift","w"], "hold": 2} | {"mouse": "left"|"right", "hold": 0.1}
    | {"look": [dx, dy]} | {"wait": 0.5}."""
    # Validate the whole batch before focusing or sending its first event.
    _validate_actions(actions)
    hwnd = focus(process)
    done = []
    for a in actions:
        if "wait" in a:
            time.sleep(float(a["wait"]))
        elif "key" in a or "keys" in a:
            names = a.get("keys") or [a["key"]]
            scans = [SCAN[n.lower()] for n in names]
            _hold([_key(s, False) for s in scans], [_key(s, True) for s in reversed(scans)], float(a.get("hold", 0.08)))
        elif "mouse" in a:
            _center_cursor(ctypes.windll.user32.GetForegroundWindow())
            down, up = MOUSE_BUTTON_FLAGS[a["mouse"]]
            _hold([_mouse(down)], [_mouse(up)], float(a.get("hold", 0.08)))
        elif "click" in a or "move_to" in a:
            # Window client coordinates (game_capture pixels before downscaling).
            x, y = a.get("click") or a["move_to"]
            pt = wintypes.POINT(int(x), int(y))
            ctypes.windll.user32.ClientToScreen(ctypes.windll.user32.GetForegroundWindow(), ctypes.byref(pt))
            ctypes.windll.user32.SetCursorPos(pt.x, pt.y)
            time.sleep(0.08)
            if "click" in a:
                down, up = MOUSE_BUTTON_FLAGS[a.get("button", "left")]
                _hold([_mouse(down)], [_mouse(up)], float(a.get("hold", 0.08)))
        elif "look" in a:
            dx, dy = a["look"]
            steps = max(1, int(max(abs(dx), abs(dy)) // 20))
            for _ in range(steps):
                _send(_mouse(MOUSEEVENTF_MOVE, int(dx / steps), int(dy / steps)))
                time.sleep(0.01)
        else:
            raise ValueError(f"unknown action {a}")
        done.append(str(a))
    return done


def post_keys(vk: int, hold: float, process: str = "FirefallClient.exe") -> None:
    """Fallback: WM_KEYDOWN/WM_KEYUP posted straight to the game window (no focus change needed)."""
    wins = _find_windows(process)
    hwnd = max(wins, key=lambda t: t[2][2] * t[2][3])[0]
    user32 = ctypes.windll.user32
    scan = user32.MapVirtualKeyW(vk, 0)
    user32.PostMessageW(hwnd, 0x0100, vk, 1 | (scan << 16))
    end = time.time() + hold
    while time.time() < end:
        time.sleep(0.03)
        user32.PostMessageW(hwnd, 0x0100, vk, 1 | (scan << 16) | (1 << 30))
    user32.PostMessageW(hwnd, 0x0101, vk, 1 | (scan << 16) | (3 << 30))

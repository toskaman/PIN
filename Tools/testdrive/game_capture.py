"""Direct game-window capture for debugging (Windows only, no extra dependency).

PrintWindow may return an old DirectX surface even when its API call succeeds.
The explicit desktop backend captures displayed client pixels and requires the target
to be foreground, fully on-screen and unobstructed at sampled points. It never focuses
the game automatically. Neither backend alone proves gameplay completion.
"""
from __future__ import annotations

import base64
import ctypes
import struct
import sys
import time
import zlib
from ctypes import wintypes
from pathlib import Path

PW_RENDERFULLCONTENT = 0x2
CAPTURE_DIR = Path(__file__).resolve().parent / "runs" / "captures"


def _find_windows(process_name: str) -> list[tuple[int, str, tuple[int, int, int, int]]]:
    user32, kernel32, psapi = ctypes.windll.user32, ctypes.windll.kernel32, ctypes.windll.psapi
    found: list[tuple[int, str, tuple[int, int, int, int]]] = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def cb(hwnd, _):
        if not user32.IsWindowVisible(hwnd):
            return True
        pid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        h = kernel32.OpenProcess(0x1000, False, pid.value)  # PROCESS_QUERY_LIMITED_INFORMATION
        if not h:
            return True
        try:
            buf = ctypes.create_unicode_buffer(520)
            size = wintypes.DWORD(520)
            # process: an executable name, or a pid ("12345" / "pid:12345") to pick one client among several.
            wanted_pid = process_name.split(":", 1)[-1] if process_name.split(":", 1)[-1].isdigit() else None
            if kernel32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)) and \
                    (str(pid.value) == wanted_pid if wanted_pid else Path(buf.value).name.lower() == process_name.lower()):
                rect = wintypes.RECT()
                user32.GetClientRect(hwnd, ctypes.byref(rect))
                title = ctypes.create_unicode_buffer(256)
                user32.GetWindowTextW(hwnd, title, 256)
                if rect.right > 64 and rect.bottom > 64:
                    found.append((hwnd, title.value, (0, 0, rect.right, rect.bottom)))
        finally:
            kernel32.CloseHandle(h)
        return True

    user32.EnumWindows(cb, 0)
    _ = psapi
    return found


def _desktop_region(hwnd: int, width: int, height: int) -> tuple[int, int, int, int]:
    user32 = ctypes.windll.user32
    if user32.GetForegroundWindow() != hwnd or user32.IsIconic(hwnd):
        raise RuntimeError('desktop capture requires the target window in the foreground and restored')
    origin = wintypes.POINT()
    if not user32.ClientToScreen(hwnd, ctypes.byref(origin)):
        raise RuntimeError('cannot resolve target client screen coordinates')
    left, top = user32.GetSystemMetrics(76), user32.GetSystemMetrics(77)
    right, bottom = left + user32.GetSystemMetrics(78), top + user32.GetSystemMetrics(79)
    if origin.x < left or origin.y < top or origin.x + width > right or origin.y + height > bottom:
        raise RuntimeError('desktop capture requires the whole client region on-screen')
    # A grid catches common menus, overlays and unrelated windows. Arbitrarily small
    # overlays can escape sampling: record this limitation in capture metadata.
    for xf in (0, .25, .5, .75, 1):
        for yf in (0, .25, .5, .75, 1):
            point = wintypes.POINT(origin.x + round((width - 1) * xf), origin.y + round((height - 1) * yf))
            owner = user32.WindowFromPoint(point)
            if owner != hwnd and user32.GetAncestor(owner, 2) != hwnd:
                raise RuntimeError('desktop capture region is covered by another window')
    return origin.x, origin.y, origin.x + width, origin.y + height


def _grab(hwnd: int, width: int, height: int, backend: str = 'printwindow') -> bytes:
    user32, gdi32 = ctypes.windll.user32, ctypes.windll.gdi32
    # ctypes defaults to 32-bit integer returns; HDC/HBITMAP are pointer-sized.
    user32.GetDC.restype = wintypes.HDC
    user32.GetDC.argtypes = [wintypes.HWND]
    user32.ReleaseDC.argtypes = [wintypes.HWND, wintypes.HDC]
    user32.PrintWindow.argtypes = [wintypes.HWND, wintypes.HDC, wintypes.UINT]
    gdi32.CreateCompatibleDC.restype = wintypes.HDC
    gdi32.CreateCompatibleDC.argtypes = [wintypes.HDC]
    gdi32.CreateCompatibleBitmap.restype = wintypes.HBITMAP
    gdi32.CreateCompatibleBitmap.argtypes = [wintypes.HDC, ctypes.c_int, ctypes.c_int]
    gdi32.SelectObject.restype = wintypes.HANDLE
    gdi32.SelectObject.argtypes = [wintypes.HDC, wintypes.HANDLE]
    gdi32.BitBlt.argtypes = [wintypes.HDC, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
                          wintypes.HDC, ctypes.c_int, ctypes.c_int, wintypes.DWORD]
    gdi32.GetDIBits.argtypes = [wintypes.HDC, wintypes.HBITMAP, wintypes.UINT, wintypes.UINT,
                             ctypes.c_void_p, ctypes.c_void_p, wintypes.UINT]
    gdi32.DeleteObject.argtypes = [wintypes.HANDLE]
    gdi32.DeleteDC.argtypes = [wintypes.HDC]
    region = _desktop_region(hwnd, width, height) if backend == 'desktop' else None
    source_hwnd = 0 if region else hwnd
    hdc_win = user32.GetDC(source_hwnd)
    hdc = gdi32.CreateCompatibleDC(hdc_win)
    bmp = gdi32.CreateCompatibleBitmap(hdc_win, width, height)
    old = gdi32.SelectObject(hdc, bmp)
    try:
        if region:
            if not gdi32.BitBlt(hdc, 0, 0, width, height, hdc_win, region[0], region[1], 0x40CC0020):
                raise RuntimeError('desktop BitBlt capture failed')
            if _desktop_region(hwnd, width, height) != region:
                raise RuntimeError('target moved during desktop capture')
        elif not user32.PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT | 0x1):
            raise RuntimeError('PrintWindow failed; use desktop backend with foreground target')
        class BITMAPINFOHEADER(ctypes.Structure):
            _fields_ = [("biSize", wintypes.DWORD), ("biWidth", wintypes.LONG), ("biHeight", wintypes.LONG),
                        ("biPlanes", wintypes.WORD), ("biBitCount", wintypes.WORD), ("biCompression", wintypes.DWORD),
                        ("biSizeImage", wintypes.DWORD), ("biXPelsPerMeter", wintypes.LONG),
                        ("biYPelsPerMeter", wintypes.LONG), ("biClrUsed", wintypes.DWORD), ("biClrImportant", wintypes.DWORD)]
        bi = BITMAPINFOHEADER(ctypes.sizeof(BITMAPINFOHEADER), width, -height, 1, 32, 0, 0, 0, 0, 0, 0)
        buf = ctypes.create_string_buffer(width * height * 4)
        # GetDIBits requires the bitmap not to be selected into a DC.
        gdi32.SelectObject(hdc, old)
        if gdi32.GetDIBits(hdc, bmp, 0, height, buf, ctypes.byref(bi), 0) != height:
            raise RuntimeError('incomplete bitmap readback')
        return buf.raw  # BGRA, top-down
    finally:
        gdi32.SelectObject(hdc, old)
        gdi32.DeleteObject(bmp)
        gdi32.DeleteDC(hdc)
        user32.ReleaseDC(source_hwnd, hdc_win)


def _png(bgra: bytes, w: int, h: int, crop: tuple[int, int, int, int] | None, max_width: int) -> tuple[bytes, int, int]:
    x0, y0, x1, y1 = crop if crop else (0, 0, w, h)
    x0, y0, x1, y1 = max(0, x0), max(0, y0), min(w, x1), min(h, y1)
    cw, ch = x1 - x0, y1 - y0
    step = max(1, -(-cw // max_width)) if max_width else 1
    ow, oh = -(-cw // step), -(-ch // step)
    rows = bytearray()
    for y in range(y0, y1, step):
        rows.append(0)
        line = bgra[(y * w + x0) * 4:(y * w + x1) * 4]
        px = line[0::4 * step], line[1::4 * step], line[2::4 * step]
        rgb = bytearray(len(px[0]) * 3)
        rgb[0::3], rgb[1::3], rgb[2::3] = px[2], px[1], px[0]
        rows += rgb
    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", ow, oh, 8, 2, 0, 0, 0)) + \
        chunk(b"IDAT", zlib.compress(bytes(rows), 6)) + chunk(b"IEND", b"")
    return png, ow, oh


def capture(process: str = "FirefallClient.exe", max_width: int = 1280, crop: list[int] | None = None,
            label: str = "", include_image: bool = True, backend: str = 'printwindow') -> tuple[dict, dict | None]:
    if backend not in ('printwindow', 'desktop'):
        raise ValueError('backend must be printwindow or desktop')
    if sys.platform != "win32":
        raise RuntimeError("game capture needs the Windows host running the client")
    wins = _find_windows(process)
    if not wins:
        raise RuntimeError(f"no visible window for {process}")
    hwnd, title, (_, _, w, h) = max(wins, key=lambda t: t[2][2] * t[2][3])
    # POINT is passed by value to WindowFromPoint, unlike most Win32 point calls.
    ctypes.windll.user32.WindowFromPoint.argtypes = [wintypes.POINT]
    ctypes.windll.user32.WindowFromPoint.restype = wintypes.HWND
    raw = _grab(hwnd, w, h, backend)
    if not any(raw[i] for i in range(0, min(len(raw), 400_000), 997)):
        raise RuntimeError("captured frame is black (window minimised or GPU surface not exposed)")
    png, ow, oh = _png(raw, w, h, tuple(crop) if crop else None, max_width)
    CAPTURE_DIR.mkdir(parents=True, exist_ok=True)
    safe = "".join(c for c in label if c.isalnum() or c in "-_")[:40]
    path = CAPTURE_DIR / f"{time.strftime('%Y%m%dT%H%M%S')}_{time.time_ns() % 1_000_000_000:09d}{'_' + safe if safe else ''}.png"
    path.write_bytes(png)
    pid = wintypes.DWORD()
    ctypes.windll.user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    meta = {"path": str(path), "window": title, "process_id": pid.value, "hwnd": hwnd, "backend": backend,
            "freshness": 'displayed desktop pixels; 5x5 occlusion sampling' if backend == 'desktop' else 'not guaranteed; PrintWindow may expose a stale GPU surface',
            "window_size": [w, h], "image_size": [ow, oh], "bytes": len(png),
            "crop": crop, "captured_at": time.strftime("%Y-%m-%dT%H:%M:%S")}
    image = {"type": "image", "mimeType": "image/png", "data": base64.b64encode(png).decode()} if include_image else None
    return meta, image

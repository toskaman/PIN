"""Bounded local evidence helpers; no process launch, global scan or review claims.

Callers supply each client's/server's log path and screenshot directories explicitly.
Log cursors are JSON serializable and retain no log content. Unterminated lines wait
for a newline; oversized lines are discarded with explicit loss accounting.
Screenshot acquisition invokes a supplied synchronous trigger, then accepts only
new/changed, stable image files inside the explicitly permitted directories.
"""
from __future__ import annotations

import base64
import hashlib
import math
import os
from pathlib import Path
import re
import struct
import time
import zlib

MAX_LOG_BYTES = 1024 * 1024
MAX_IMAGE_BYTES = 16 * 1024 * 1024
_SECRET = re.compile(
    r'''(?i)(["']?(?:password|passwd|pwd|token|access_token|refresh_token|api[_-]?key|secret|authorization|cookie)["']?\s*[:=]\s*)(?:"[^"\r\n]*"|'[^'\r\n]*'|[^\s,;}]+)'''
)
_BEARER = re.compile(r"(?i)\b(Bearer|Basic)\s+[^\s,;]+")
_URL_AUTH = re.compile(r"(https?://)[^\s/@:]+:[^\s/@]+@", re.I)
_AUTH_HEADER = re.compile(r"(?im)(\b(?:authorization|cookie|set-cookie)\s*:\s*)[^\r\n]+")


def redact_credentials(text):
    """Redact common credential assignments, auth headers and URL credentials."""
    text = _AUTH_HEADER.sub(r"\1[REDACTED]", text)
    text = _BEARER.sub(r"\1 [REDACTED]", text)
    text = _SECRET.sub(r"\1[REDACTED]", text)
    return _URL_AUTH.sub(r"\1[REDACTED]@", text)


def _limit(value, upper, name):
    if isinstance(value, bool) or not isinstance(value, int) or not 1 <= value <= upper:
        raise ValueError(f"{name} must be an integer between 1 and {upper}")
    return value


def _identity(path, stat):
    return [str(path), stat.st_dev, stat.st_ino]


def _anchor(stream, offset):
    stream.seek(max(0, offset - 64))
    return hashlib.sha256(stream.read(min(offset, 64))).hexdigest()


def read_log_chunk(path, cursor=None, max_bytes=65536):
    """Read complete UTF-8 lines incrementally with explicit rotation/loss flags.

    ``cursor`` must come from a prior result for this exact path. ``dropped_bytes``
    describes discarded oversized lines this call, not undiscoverable rotated data.
    ``gap_detected`` flags lost continuity, including rotation/truncation.
    """
    _limit(max_bytes, MAX_LOG_BYTES, "max_bytes")
    path = Path(path).resolve(strict=True)
    if not path.is_file():
        raise ValueError("Log path must identify a regular file")
    cursor = cursor or {}
    if not isinstance(cursor, dict):
        raise ValueError("cursor must be an object from read_log_chunk")
    offset = cursor.get("offset", 0)
    if isinstance(offset, bool) or not isinstance(offset, int) or offset < 0:
        raise ValueError("cursor offset must be a nonnegative integer")
    if cursor and cursor.get("path") != str(path):
        raise ValueError("cursor belongs to a different log path")
    with path.open("rb") as stream:
        stat = os.fstat(stream.fileno())
        identity = _identity(path, stat)
        rotated = bool(cursor and cursor.get("identity") != identity)
        truncated = bool(cursor and not rotated and (
            stat.st_size < offset or cursor.get("anchor") != _anchor(stream, offset)))
        skipping = bool(cursor.get("skipping_line", False))
        if rotated or truncated:
            offset, skipping = 0, False
        stream.seek(offset)
        data = stream.read(max_bytes)
        dropped = 0
        output = b""
        consumed = 0
        if skipping:
            newline = data.find(b"\n")
            consumed = len(data) if newline < 0 else newline + 1
            dropped += consumed
            skipping = newline < 0
        rest = data[consumed:]
        if not skipping and rest:
            last = rest.rfind(b"\n")
            if last >= 0:
                output = rest[:last + 1]
                consumed += last + 1
            elif len(data) == max_bytes:
                consumed += len(rest)
                dropped += len(rest)
                skipping = True
        offset += consumed
        next_cursor = dict(path=str(path), identity=identity, offset=offset,
                           anchor=_anchor(stream, offset), skipping_line=skipping)
    raw = output.decode("utf-8", errors="replace")
    text = redact_credentials(raw)
    return dict(path=str(path), text=text, cursor=next_cursor, rotated=rotated,
                truncated=truncated, dropped_bytes=dropped,
                gap_detected=rotated or truncated or dropped > 0,
                has_more=offset < stat.st_size, redacted=text != raw,
                pending_incomplete_line=offset < stat.st_size and not skipping,
                observed_size=stat.st_size)


def _inside(path, roots):
    resolved = Path(path).resolve(strict=True)
    if roots is not None:
        permitted = [Path(root).resolve(strict=True) for root in roots]
        if not permitted or not any(resolved.is_relative_to(root) for root in permitted):
            raise ValueError("Evidence path escapes the explicitly allowed directories")
    if not resolved.is_file():
        raise ValueError("Evidence path must identify a regular file")
    return resolved


def image_dimensions(data):
    """Validate PNG IHDR/CRC or JPEG SOF dimensions without decoding pixels."""
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        if len(data) < 33 or data[8:16] != b"\0\0\0\rIHDR":
            raise ValueError("Invalid or truncated PNG IHDR")
        if zlib.crc32(data[12:29]) & 0xffffffff != struct.unpack(">I", data[29:33])[0]:
            raise ValueError("Invalid PNG IHDR checksum")
        width, height = struct.unpack(">II", data[16:24])
        mime = "image/png"
    elif data.startswith(b"\xff\xd8"):
        position = 2
        width = height = 0
        while position < len(data):
            if data[position] != 0xff:
                raise ValueError("Invalid JPEG marker")
            while position < len(data) and data[position] == 0xff:
                position += 1
            if position >= len(data):
                break
            marker = data[position]
            position += 1
            if marker in (0xd9, 0xda):
                break
            if marker in (0x01, 0xd8) or 0xd0 <= marker <= 0xd7:
                continue
            if position + 2 > len(data):
                break
            size = struct.unpack(">H", data[position:position + 2])[0]
            if size < 2 or position + size > len(data):
                raise ValueError("Truncated JPEG segment")
            if marker in (0xc0, 0xc1, 0xc2, 0xc3, 0xc5, 0xc6, 0xc7,
                          0xc9, 0xca, 0xcb, 0xcd, 0xce, 0xcf):
                if size < 8:
                    raise ValueError("Invalid JPEG frame header")
                height, width = struct.unpack(">HH", data[position + 3:position + 7])
                break
            position += size
        if not width or not height:
            raise ValueError("JPEG has no valid frame dimensions")
        mime = "image/jpeg"
    else:
        raise ValueError("Expected PNG or JPEG image header")
    if not 0 < width <= 100000 or not 0 < height <= 100000:
        raise ValueError("Image dimensions outside supported range")
    return width, height, mime


def file_evidence(path, max_bytes=8 * 1024 * 1024, include_base64=False,
                  allowed_roots=None, require_image=True):
    """Return bounded digest/metadata; image content is never declared reviewed.

    ``require_image=False`` permits arbitrary evidence files, without an image MCP
    block. Pixel decode/render verification remains the reviewer's responsibility.
    """
    _limit(max_bytes, MAX_IMAGE_BYTES, "max_bytes")
    path = _inside(path, allowed_roots)
    with path.open("rb") as stream:
        before = os.fstat(stream.fileno())
        if not 0 < before.st_size <= max_bytes:
            raise ValueError("Evidence is empty or exceeds the configured byte limit")
        data = stream.read(max_bytes + 1)
        after = os.fstat(stream.fileno())
    if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns) or len(data) != before.st_size:
        raise ValueError("Evidence changed while being read; reacquire a stable file")
    current = _inside(path, allowed_roots).stat()
    if (current.st_dev, current.st_ino, current.st_size, current.st_mtime_ns) != (
            before.st_dev, before.st_ino, before.st_size, before.st_mtime_ns):
        raise ValueError("Evidence file changed or was replaced while being read")
    result = dict(path=str(path), size_bytes=len(data), mtime_ns=before.st_mtime_ns,
                  sha256=hashlib.sha256(data).hexdigest(), reviewed=False,
                  validation="file_digest_only")
    if require_image:
        width, height, mime = image_dimensions(data)
        result.update(width=width, height=height, mime_type=mime,
                      validation="image_header_only")
        if include_base64:
            result["image_content"] = dict(type="image", mimeType=mime,
                                            data=base64.b64encode(data).decode("ascii"))
    elif include_base64:
        raise ValueError("MCP image content requires a PNG or JPEG image")
    return result


def _snapshot(directories, max_files=4096):
    result = {}
    inspected = 0
    for directory in directories:
        with os.scandir(directory) as entries:
            for entry in entries:
                inspected += 1
                if inspected > max_files:
                    raise ValueError("Screenshot directories contain too many entries; use dedicated directories")
                if Path(entry.name).suffix.lower() not in (".png", ".jpg", ".jpeg"):
                    continue
                path = _inside(entry.path, directories)
                stat = path.stat()
                result[str(path)] = (stat.st_dev, stat.st_ino, stat.st_size, stat.st_mtime_ns)
    return result


def acquire_screenshot(trigger, directories, timeout_seconds=10, poll_seconds=.2,
                       max_bytes=8 * 1024 * 1024, include_base64=False):
    """Trigger capture and wait for a fresh stable artifact in explicit directories.

    Trigger acceptance alone never establishes capture success. Stability means
    unchanged metadata on two polls; stale/empty/header-invalid files cannot pass.
    Trigger duration is controlled by its caller; the artifact wait is bounded.
    """
    _limit(max_bytes, MAX_IMAGE_BYTES, "max_bytes")
    for value, name, upper in ((timeout_seconds, "timeout_seconds", 60),
                               (poll_seconds, "poll_seconds", 5)):
        if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or not 0 < value <= upper:
            raise ValueError(f"{name} must be finite and between 0 and {upper}")
    if poll_seconds > timeout_seconds:
        raise ValueError("poll_seconds must not exceed timeout_seconds")
    if not callable(trigger):
        raise ValueError("trigger must be a callable")
    if isinstance(directories, (str, bytes, Path)):
        raise ValueError("directories must be a list of explicitly supplied directories")
    directories = list(directories)
    if not 1 <= len(directories) <= 16:
        raise ValueError("Supply between 1 and 16 screenshot directories")
    directories = [Path(directory).resolve(strict=True) for directory in directories]
    if not directories or any(not directory.is_dir() for directory in directories):
        raise ValueError("Supply existing screenshot directories for this client")
    baseline = _snapshot(directories)
    trigger_result = trigger()
    deadline = time.monotonic() + timeout_seconds
    previous = {}
    last_error = "No fresh nonempty screenshot was produced"
    while time.monotonic() < deadline:
        current = _snapshot(directories)
        for path, signature in sorted(current.items(), key=lambda item: item[1][3], reverse=True):
            if signature == baseline.get(path) or signature[2] == 0:
                continue
            if previous.get(path) == signature:
                try:
                    evidence = file_evidence(path, max_bytes=max_bytes,
                                             include_base64=include_base64,
                                             allowed_roots=directories)
                except (ValueError, OSError) as error:
                    last_error = str(error)
                    continue
                return dict(trigger_result=trigger_result, evidence=evidence,
                            fresh=True, stable=True, reviewed=False)
        previous = current
        time.sleep(min(poll_seconds, max(0, deadline - time.monotonic())))
    raise TimeoutError(f"Screenshot evidence unavailable: {last_error}")

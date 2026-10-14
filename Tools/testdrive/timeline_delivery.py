"""Whole-event MCP pages and bounded diagnostic artifacts, without gameplay claims."""
from __future__ import annotations

import hashlib
import json
from pathlib import Path
import re
import uuid

from .evidence import redact_credentials
from .session import ScenarioBlocked


def bound_page(page, max_chars=180000):
    """Retain a prefix; the cursor stops at the last event actually delivered."""
    def size(value):
        return len(json.dumps(value, indent=1, ensure_ascii=False, default=str))

    if size(page) <= max_chars:
        return page
    entries = page.get("entries", [])

    def prefix(count):
        return dict(page, entries=entries[:count], next=entries[count - 1]["seq"],
                    server_next=page.get("next"), response_limited=True)

    if not entries or size(prefix(1)) > max_chars:
        raise ScenarioBlocked("Timeline event exceeds reply budget; use timeline_export. Read cursor unchanged.")
    low, high = 1, len(entries)
    while low < high:
        middle = (low + high + 1) // 2
        if size(prefix(middle)) <= max_chars:
            low = middle
        else:
            high = middle - 1
    return prefix(low)


_SECRET_KEY = re.compile(r"^(password|passwd|pwd|token|access_token|refresh_token|api[_-]?key|secret|authorization|cookie)$", re.I)


def _redacted(value):
    # Redact before encoding so replacing a quoted credential cannot break JSON.
    if isinstance(value, dict):
        return {key: "[REDACTED]" if _SECRET_KEY.fullmatch(str(key)) else _redacted(item)
                for key, item in value.items()}
    if isinstance(value, list):
        return [_redacted(item) for item in value]
    return redact_credentials(value) if isinstance(value, str) else value


def export_range(endpoint, directory, *, since, until, max_pages=16, page_size=200,
                 max_bytes=16 * 1024 * 1024, src=None, kind=None):
    """Stream since < seq < until into a new JSONL file; partial delivery is explicit."""
    for value, lower, upper, name in ((since, 0, 2**63 - 1, "since"), (until, 1, 2**63 - 1, "until"),
                                    (max_pages, 1, 64, "max_pages"), (page_size, 1, 2000, "page_size"),
                                    (max_bytes, 1, 64 * 1024 * 1024, "max_bytes")):
        if isinstance(value, bool) or not isinstance(value, int) or not lower <= value <= upper:
            raise ValueError(f"invalid {name}")
    if until <= since:
        raise ValueError("until must exceed since (exclusive end)")
    directory = Path(directory)
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / (uuid.uuid4().hex + ".jsonl")
    cursor, written, count, pages, gap = since, 0, 0, 0, False
    digest = hashlib.sha256()
    complete, reason = since >= until - 1, "range_end" if since >= until - 1 else "page_limit"
    with path.open("xb") as stream:
        while not complete and pages < max_pages:
            page = endpoint.timeline(since=cursor, limit=page_size, src=src, kind=kind)
            pages += 1
            gap = gap or bool(page.get("truncated"))
            page_start = cursor
            byte_stop = False
            for entry in page.get("entries", []):
                seq = entry.get("seq")
                if isinstance(seq, bool) or not isinstance(seq, int) or seq <= cursor:
                    raise ValueError(f"non-monotonic timeline; partial artifact retained at {path}")
                gap = gap or seq > cursor + 1
                if seq >= until:
                    complete, reason = True, "range_end"
                    break
                row = (json.dumps(_redacted(entry), ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
                if written + len(row) > max_bytes:
                    byte_stop, reason = True, "byte_limit"
                    break
                stream.write(row)
                digest.update(row)
                written += len(row)
                count += 1
                cursor = seq
            if byte_stop:
                break
            next_cursor = int(page.get("next", cursor))
            if next_cursor < cursor:
                raise ValueError(f"timeline cursor regressed; partial artifact retained at {path}")
            if complete or next_cursor >= until - 1:
                cursor, complete, reason = until - 1, True, "range_end"
            elif next_cursor <= page_start:
                gap, reason = True, "range_unavailable"
                break
            else:
                cursor = next_cursor
    return {"path": str(path.resolve()), "sha256": digest.hexdigest(), "bytes": written,
            "entries_count": count, "since": since, "until": until, "next": cursor,
            "complete": complete, "stop_reason": reason, "potential_ring_gap": gap, "pages": pages,
            "loss_check": "sequence discontinuities may also be caused by source filters",
            "filters": {"src": src, "kind": kind}, "gameplay_assertions_checked": False}

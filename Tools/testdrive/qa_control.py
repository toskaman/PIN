"""Explicit multi-hub QA orchestration. Importing this module starts nothing."""
from __future__ import annotations

from concurrent.futures import ThreadPoolExecutor
import math
import threading
import time
import hashlib
from pathlib import Path
import re


def batch_clients(resolve, actions, timeout=30):
    """Queue one action per exact agent concurrently; this is NOT a same-tick barrier.

    Preflight every participant before enqueueing. A partial enqueue cannot be
    rolled back; return individual records, never blindly retry a failed batch.
    """
    if not isinstance(actions, list) or not 1 <= len(actions) <= 32:
        raise ValueError("actions must contain 1..32 participants")
    if isinstance(timeout, bool) or not math.isfinite(timeout) or not 0.1 <= timeout <= 60:
        raise ValueError("timeout must be 0.1..60 seconds")
    prepared, seen, inventories = [], set(), {}
    for action in actions:
        if not isinstance(action, dict):
            raise ValueError("each action must be an object")
        name, target = action.get("hub", "default"), action.get("target")
        if not isinstance(target, str) or not target or target == "*":
            raise ValueError("an exact agent id is required")
        exact_id = target.removeprefix("agent:")
        if (name, exact_id) in seen:
            raise ValueError("one action per participant per batch")
        seen.add((name, exact_id))
        endpoint = resolve(name)
        if name not in inventories:
            inventories[name] = {a["id"]: a for a in endpoint.agents()}
        agent = inventories[name].get(exact_id)
        if agent is None:
            raise ValueError("target is not an active exact agent id")
        expected = action.get("expected_char_guid")
        if expected is not None and str(agent.get("char_guid")) != str(expected):
            raise ValueError("agent/character pairing changed")
        op, args = action.get("op"), action.get("args", {})
        if not isinstance(op, str) or not op or not isinstance(args, dict):
            raise ValueError("op and object args are required")
        prepared.append((endpoint, action))
    barrier = threading.Barrier(len(prepared))
    origin = time.monotonic_ns()

    def submit(pair):
        endpoint, action = pair
        barrier.wait(timeout=5)
        row = {"hub": action.get("hub", "default"), "target": action["target"],
               "op": action["op"], "dispatch_offset_ms": (time.monotonic_ns()-origin)/1e6}
        try:
            row["command"] = endpoint.enqueue(action["op"], action.get("args", {}),
                "agent:" + action["target"].removeprefix("agent:"), timeout_ms=int(timeout*1000), wait_ms=0)
        except Exception as exc:
            row.update(status="ENQUEUE_FAILED", error=type(exc).__name__)
        return row

    with ThreadPoolExecutor(max_workers=len(prepared)) as pool:
        rows = list(pool.map(submit, prepared))
    deadline = time.monotonic() + timeout

    def collect(item):
        row, endpoint = item
        if "command" not in row:
            return row
        cmd = row["command"]
        try:
            while cmd.get("state") != "completed" and time.monotonic() < deadline:
                cmd = endpoint.command(cmd["id"], wait_ms=min(1000, max(1, int((deadline-time.monotonic())*1000))))
            row["command"] = cmd
            row["status"] = ("ACKNOWLEDGED" if cmd.get("success") else "COMMAND_FAILED") if cmd.get("state") == "completed" else "TIMEOUT_UNKNOWN"
        except Exception as exc:
            row.update(status="COMPLETION_UNKNOWN", error=type(exc).__name__)
        return row

    with ThreadPoolExecutor(max_workers=len(rows)) as pool:
        rows = list(pool.map(collect, zip(rows, [endpoint for endpoint, _ in prepared])))
    offsets = [r["dispatch_offset_ms"] for r in rows]
    return {"participants": rows, "dispatch_skew_ms": max(offsets)-min(offsets),
            "same_tick_guaranteed": False, "gameplay_assertions_checked": False,
            "retry_safe": False}


def timeline_range(endpoint, since, until=None, max_pages=16, page_size=1000):
    """Bounded pagination with explicit completeness; ring losses remain visible."""
    if not 1 <= max_pages <= 64 or not 1 <= page_size <= 2000 or since < 0:
        raise ValueError("invalid timeline bounds")
    entries, pages, cursor, complete = [], [], since, False
    for _ in range(max_pages):
        page = endpoint.timeline(since=cursor, limit=page_size)
        batch = page.get("entries", [])
        pages.append({k: v for k, v in page.items() if k != "entries"})
        entries.extend(e for e in batch if until is None or int(e["seq"]) < until)
        next_cursor = int(page.get("next", cursor))
        if until is not None and (next_cursor >= until or any(int(e["seq"]) >= until for e in batch)):
            complete = True
            cursor = next_cursor
            break
        if not batch or next_cursor <= cursor:
            complete = until is None
            cursor = next_cursor
            break
        cursor = next_cursor
    sequence = [since] + [int(e["seq"]) for e in entries]
    loss = any(right > left+1 for left, right in zip(sequence, sequence[1:])) or any(p.get("truncated") for p in pages)
    return {"entries": entries, "next": cursor, "complete": complete,
            "potential_ring_gap": loss, "pages": pages,
            "loss_check": "sequence discontinuities may also be caused by source filters"}


def plan_inventory(path, offset=0, limit=200):
    """Inventory obligations without interpreting checklist text as executed proof.

    This is a requirements denominator, not the atomic content/variant denominator.
    Every requirement still needs inventory expansion, executable steps and oracles.
    """
    if isinstance(offset, bool) or not isinstance(offset, int) or offset < 0 or not 1 <= limit <= 1000:
        raise ValueError("invalid inventory pagination")
    source = Path(path).resolve(strict=True)
    with source.open("rb") as stream:
        raw = stream.read(4*1024*1024+1)
    if len(raw) > 4*1024*1024:
        raise ValueError("plan exceeds 4 MiB")
    rows, seen, duplicates = [], set(), []
    for line_number, line in enumerate(raw.decode("utf-8-sig").splitlines(), 1):
        match = re.match(r"^\|\s*((?:\d+|G)\.\d+)\s*\|", line)
        if not match:
            continue
        case = match[1]
        if case in seen:
            duplicates.append(case)
        seen.add(case)
        rows.append({"id": case, "line": line_number, "requirement": line,
                     "execution_status": "NOT_RUN", "executable_binding": "UNMAPPED"})
    return {"path": str(source), "sha256": hashlib.sha256(raw).hexdigest(),
            "requirements_count": len(rows), "duplicate_ids": duplicates,
            "offset": offset, "next_offset": offset+min(limit, max(0, len(rows)-offset)),
            "has_more": offset+limit < len(rows), "requirements": rows[offset:offset+limit],
            "atomic_content_variants_expanded": False, "all_tests_executable": False}

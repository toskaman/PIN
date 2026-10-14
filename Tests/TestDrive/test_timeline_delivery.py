"""A rejected MCP reply must not consume diagnostics; exports retain whole events."""
import hashlib
import json

import pytest

from Tools.testdrive import mcp_server as mcp


class Endpoint:
    url, token = "http://fixture", "fixture-token"

    def __init__(self, entries):
        self.entries = entries

    def timeline(self, since=0, limit=200, src=None, kind=None, wait_ms=0):
        rows = [e for e in self.entries if e["seq"] > since][:limit]
        return {"entries": rows, "next": rows[-1]["seq"] if rows else since, "truncated": False}


def call(name, args):
    return mcp.dispatch({"jsonrpc": "2.0", "id": 1, "method": "tools/call",
                         "params": {"name": name, "arguments": args}})["result"]


@pytest.fixture
def install(monkeypatch, tmp_path):
    monkeypatch.setattr(mcp, "ROOT", tmp_path)
    monkeypatch.setattr(mcp, "_timeline_cursors", {})

    def setup(rows):
        endpoint = Endpoint(rows)
        monkeypatch.setattr(mcp, "hub", lambda: endpoint)
        return endpoint
    return setup


def test_large_page_is_delivered_without_losing_tail(install):
    install([{"seq": i, "data": "x" * 60000} for i in range(1, 7)])
    seen = []
    for _ in range(6):
        reply = call("timeline", {"limit": 6})
        assert not reply.get("isError"), reply
        page = json.loads(reply["content"][0]["text"])
        seen.extend(e["seq"] for e in page["entries"])
        if page["next"] == 6:
            break
    assert seen == list(range(1, 7))


def test_single_oversized_entry_does_not_consume_cursor(install):
    install([{"seq": 1, "data": "x" * 210000}])
    reply = call("timeline", {})
    assert reply.get("isError") is True
    assert not mcp._timeline_cursors
    assert "timeline_export" in reply["content"][0]["text"]


def test_ring_loss_flag_survives_reply_bounding(install):
    endpoint = install([{"seq": i, "data": "x" * 70000} for i in range(5, 9)])
    original = endpoint.timeline
    endpoint.timeline = lambda **kwargs: dict(original(**kwargs), truncated=True)
    page = json.loads(call("timeline", {})["content"][0]["text"])
    assert page["truncated"] is True
    assert page["response_limited"] is True
    assert page["next"] == page["entries"][-1]["seq"] < 8


def test_export_big_event_and_redacts_valid_json(install):
    install([{"seq": 1, "data": {"token": "DO-NOT-EXPORT", "message": "x" * 210000}},
             {"seq": 2, "data": "Authorization: Bearer DO-NOT-EXPORT"}])
    reply = call("timeline_export", {"since": 0, "until": 3})
    assert not reply.get("isError"), reply
    meta = json.loads(reply["content"][0]["text"])
    from pathlib import Path
    raw = Path(meta["path"]).read_bytes()
    rows = [json.loads(line) for line in raw.decode().splitlines()]
    assert [r["seq"] for r in rows] == [1, 2]
    assert b"DO-NOT-EXPORT" not in raw
    assert rows[0]["data"]["token"] == "[REDACTED]"
    assert meta["complete"] is True
    assert meta["sha256"] == hashlib.sha256(raw).hexdigest()
    assert meta["bytes"] == len(raw)
    assert meta["gameplay_assertions_checked"] is False


def test_export_byte_bound_keeps_next_at_last_written_event(install):
    install([{"seq": i, "data": "x" * 100} for i in range(1, 4)])
    meta = json.loads(call("timeline_export", {"since": 0, "until": 4, "max_bytes": 180})["content"][0]["text"])
    assert meta["entries_count"] == 1
    assert meta["next"] == 1
    assert meta["complete"] is False
    assert meta["stop_reason"] == "byte_limit"


def test_export_page_limit_reports_partial_and_gap(install):
    install([{"seq": i} for i in (5, 6, 7)])
    meta = json.loads(call("timeline_export", {"since": 0, "until": 8, "page_size": 1, "max_pages": 1})["content"][0]["text"])
    assert meta["complete"] is False
    assert meta["next"] == 5
    assert meta["potential_ring_gap"] is True
    assert meta["stop_reason"] == "page_limit"


@pytest.mark.parametrize("args", [{"since": -1, "until": 2}, {"since": 2, "until": 1},
                                  {"since": 0, "until": 2, "max_pages": 65},
                                  {"since": 0, "until": 2, "max_bytes": 0}])
def test_export_rejects_invalid_bounds_before_creating_files(install, tmp_path, args):
    install([])
    assert call("timeline_export", args).get("isError") is True
    assert not list(tmp_path.rglob("*.jsonl"))


def test_export_artifacts_are_unique_and_do_not_move_read_cursor(install):
    install([{"seq": 1}])
    metas = [json.loads(call("timeline_export", {"since": 0, "until": 2})["content"][0]["text"]) for _ in range(2)]
    assert metas[0]["path"] != metas[1]["path"]
    assert not mcp._timeline_cursors


def test_export_evicted_range_cannot_hide_missing_history(install):
    install([{"seq": 50}])
    meta = json.loads(call("timeline_export", {"since": 0, "until": 10})["content"][0]["text"])
    assert meta["entries_count"] == 0
    assert meta["potential_ring_gap"] is True


def test_export_utf8_byte_budget_keeps_whole_event(install):
    from pathlib import Path
    install([{"seq": i, "data": "é" * 50} for i in (1, 2)])
    meta = json.loads(call("timeline_export", {"since": 0, "until": 3, "max_bytes": 170})["content"][0]["text"])
    assert meta["entries_count"] == 1
    assert meta["bytes"] <= 170
    assert json.loads(Path(meta["path"]).read_text(encoding="utf-8").strip())["seq"] == 1


def test_export_nonmonotonic_history_is_rejected(install):
    endpoint = install([])
    endpoint.timeline = lambda **kwargs: {"entries": [{"seq": 2}, {"seq": 1}], "next": 2}
    reply = call("timeline_export", {"since": 0, "until": 3})
    assert reply.get("isError") is True
    assert "non-monotonic" in reply["content"][0]["text"]

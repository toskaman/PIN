"""QA orchestration regression specifications. Prepared, not run during audit."""
import json
import pytest
from Tools.testdrive import mcp_server as mcp
from Tools.testdrive.qa_control import batch_clients, timeline_range


class Endpoint:
    def __init__(self):
        self.sent = []

    def agents(self):
        return [{"id": "A", "char_guid": "100"}, {"id": "B", "char_guid": "200"}]

    def enqueue(self, op, args, target, **kwargs):
        self.sent.append(target)
        return {"id": target, "state": "completed", "success": True, "value": True}


def test_batch_preflights_all_before_any_enqueue():
    endpoint = Endpoint()
    with pytest.raises(ValueError):
        batch_clients(lambda _: endpoint, [{"target": "A", "op": "ping"}, {"target": "missing", "op": "ping"}])
    assert endpoint.sent == []


def test_batch_uses_exact_agent_selectors_and_does_not_claim_gameplay_pass():
    endpoint = Endpoint()
    result = batch_clients(lambda _: endpoint, [{"target": "A", "op": "ping"}, {"target": "agent:B", "op": "ping"}])
    assert set(endpoint.sent) == {"agent:A", "agent:B"}
    assert result["same_tick_guaranteed"] is False
    assert result["gameplay_assertions_checked"] is False
    assert {r["status"] for r in result["participants"]} == {"ACKNOWLEDGED"}


def test_pairing_changed_blocks_batch():
    with pytest.raises(ValueError):
        batch_clients(lambda _: Endpoint(), [{"target": "A", "op": "ping", "expected_char_guid": "200"}])


def test_alias_duplicate_blocks_before_enqueue():
    endpoint = Endpoint()
    with pytest.raises(ValueError):
        batch_clients(lambda _: endpoint, [{"target": "A", "op": "ping"}, {"target": "agent:A", "op": "ping"}])
    assert endpoint.sent == []


def test_timeline_reports_incomplete_and_gap():
    class Pages:
        def timeline(self, since, limit):
            return {"entries": [{"seq": since + 5}], "next": since + 5}
    result = timeline_range(Pages(), 0, 100, max_pages=2)
    assert result["complete"] is False
    assert result["potential_ring_gap"] is True


def test_missing_required_input_never_calls_handler(monkeypatch):
    calls = []
    monkeypatch.setitem(mcp.TOOLS, "fixture", ("", mcp._schema({"name": mcp.S}, ["name"]), calls.append))
    result = mcp.dispatch({"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": "fixture", "arguments": {}}})
    assert result["result"]["isError"] is True
    assert calls == []


def test_media_result_preserves_image_block(monkeypatch):
    block = {"type": "image", "mimeType": "image/png", "data": "fixture"}
    monkeypatch.setitem(mcp.TOOLS, "fixture", ("", mcp._schema({}), lambda _: mcp.MediaResult({"reviewed": False}, block)))
    result = mcp.dispatch({"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": "fixture"}})
    assert result["result"]["content"][1] == block
    assert json.loads(result["result"]["content"][0]["text"])["reviewed"] is False


def test_press_blocks_without_console_side_effect(monkeypatch):
    monkeypatch.setattr(mcp, "hub", lambda: pytest.fail("unsupported input must not reach hub"))
    with pytest.raises(mcp.ScenarioBlocked):
        mcp._press("Fire", 1)


def test_hub_scope_is_reset_after_tool_failure(monkeypatch):
    def fail(_):
        assert mcp._hub_scope.get() == "secondary"
        raise ValueError("fixture")
    monkeypatch.setitem(mcp.TOOLS, "fixture", ("", mcp._schema({"hub": mcp.S}), fail))
    mcp.dispatch({"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": "fixture", "arguments": {"hub": "secondary"}}})
    assert mcp._hub_scope.get() == "default"

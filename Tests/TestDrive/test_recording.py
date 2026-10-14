import json

from Tools.testdrive.recording import record_json


def test_recording_preserves_valid_outer_and_embedded_json_after_redaction():
    reply = {"result": {"content": [{"type": "text", "text": json.dumps({"entries": [
        {"seq": 1, "data": {"token": "NEVER-PERSIST", "message": "Bearer NEVER-PERSIST"}}]})}]}}
    raw = record_json(reply)
    assert "NEVER-PERSIST" not in raw
    decoded = json.loads(json.loads(raw)["result"]["content"][0]["text"])
    assert decoded["entries"][0]["data"]["token"] == "[REDACTED]"
    assert decoded["entries"][0]["seq"] == 1


def test_recording_keeps_plain_logs_and_batch_objects_readable():
    raw = record_json([{"result": {"token": "NEVER-PERSIST"}},
                       {"result": "Authorization: Bearer NEVER-PERSIST"}])
    assert "NEVER-PERSIST" not in raw
    rows = json.loads(raw)
    assert rows[0]["result"]["token"] == "[REDACTED]"
    assert rows[1]["result"].startswith("Authorization:")

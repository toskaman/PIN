"""Credential-safe JSON recording, including JSON embedded in MCP text blocks."""
import json

from .timeline_delivery import _redacted


def record_json(value):
    clean = _redacted(value)
    if isinstance(value, dict) and isinstance(value.get("result"), dict):
        original_blocks = value["result"].get("content", [])
        clean_blocks = clean["result"].get("content", [])
        for original, block in zip(original_blocks, clean_blocks):
            if original.get("type") == "text":
                try:
                    inner = json.loads(original["text"])
                except (ValueError, TypeError, KeyError):
                    continue
                block["text"] = json.dumps(_redacted(inner), ensure_ascii=False)
    return json.dumps(clean, indent=2, ensure_ascii=False)

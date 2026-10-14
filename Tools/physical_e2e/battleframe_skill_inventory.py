"""Join SDB graph and simulated runtime audits without claiming retail parity."""

from __future__ import annotations

import argparse
import csv
import json
from collections import Counter
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
AUDIT = ROOT / "research" / "audit"
DEFAULT_OUTPUT = ROOT / "research" / "testing" / "BATTLEFRAME_SKILL_ROWS_20260927.tsv"
FIELDS = (
    "category", "ability", "name", "example_item", "item_variants", "graph_chains",
    "graph_effects", "static_clean", "static_placeholders", "static_errors",
    "runtime_exception", "runtime_errors", "runtime_placeholders",
    "hostile_damage", "friend_health_delta", "self_health_delta", "self_effects",
    "hostile_effects", "friend_effects", "spawned", "projectiles",
    "unlock_test", "gss_slot_test", "retail_parity",
)


def _read(path: Path) -> list[dict[str, str]]:
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream, delimiter="\t")
        rows = list(reader)
    if not rows or any(None in row for row in rows):
        raise ValueError(f"malformed TSV: {path}")
    return rows


def build_rows(audit_dir: Path = AUDIT) -> list[dict[str, str]]:
    static = _read(audit_dir / "static_audit.tsv")
    runtime = _read(audit_dir / "runtime_audit.tsv")
    runtime_by_key = {(row["category"], row["ability"]): row for row in runtime}
    if len(runtime_by_key) != len(runtime):
        raise ValueError("duplicate runtime category/ability key")
    result = []
    for row in static:
        category = row["category"]
        if not (category.startswith("frame:") or category in
                {"frame-core", "frame-default", "frame-module", "perk"}):
            continue
        key = (category, row["ability"])
        if key not in runtime_by_key:
            raise ValueError(f"runtime audit missing {key}")
        run = runtime_by_key[key]
        result.append({
            "category": category, "ability": row["ability"], "name": row["name"],
            "example_item": row["example_item"], "item_variants": row["items"],
            "graph_chains": row["chains"], "graph_effects": row["effects"],
            "static_clean": row["clean"], "static_placeholders": row["placeholders"],
            "static_errors": row["errors"], "runtime_exception": run["exception"],
            "runtime_errors": run["errors"], "runtime_placeholders": run["placeholders_hit"],
            "hostile_damage": run["hostile_dmg"], "friend_health_delta": run["friend_dhp"],
            "self_health_delta": run["self_dhp"], "self_effects": run["self_fx"],
            "hostile_effects": run["hostile_fx"], "friend_effects": run["friend_fx"],
            "spawned": run["spawned"], "projectiles": run["projectiles"],
            "unlock_test": "UNVERIFIED", "gss_slot_test": "UNVERIFIED",
            "retail_parity": "UNVERIFIED",
        })
    return result


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--audit-dir", type=Path, default=AUDIT)
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    args = parser.parse_args()
    rows = build_rows(args.audit_dir)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=FIELDS, delimiter="\t", lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
    summary = {
        "rows": len(rows),
        "categories": dict(sorted(Counter(row["category"] for row in rows).items())),
        "static_clean": sum(row["static_clean"] == "True" for row in rows),
        "static_placeholder_rows": sum(bool(row["static_placeholders"]) for row in rows),
        "static_error_rows": sum(bool(row["static_errors"]) for row in rows),
        "runtime_exception_rows": sum(bool(row["runtime_exception"]) for row in rows),
        "runtime_error_rows": sum(bool(row["runtime_errors"]) for row in rows),
        "runtime_placeholder_rows": sum(bool(row["runtime_placeholders"]) for row in rows),
    }
    print(json.dumps(summary, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

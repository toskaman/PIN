"""TestDrive coverage: what one or more runs actually exercised, against what exists in the code base.

The universes come from the sources (so they follow the code without manual lists):
  client.ops         ``OPS.<name>`` in client_testdrive/system/gui/lib/lib_PINTestDrive.lua
  client.snapshot    ``SNAPSHOT_SECTIONS.<name>`` in the same file
  client.events      ``<Event name="ON_*">`` forwarded by the generated PINTestDrive components
  client.api         ``Namespace.Function(`` calls in the first-party UI Lua shipped with the client patch
  server.bus         ``*Event`` types under UdpHosts/GameServer/Systems (the hub subscribes to all of them)
  server.handlers    ``[MessageID]`` methods of the GSS controllers (c2s handled by the server)
  server.admin       ``[ServerCommand]`` admin commands (fixtures)
  wire.s2c           server-to-client messages/views seen (observed only: the full list lives in AeroMessages)
and the observations come from the runs' timelines (``timeline.jsonl``) and results (``run.json``).
"""
from __future__ import annotations

import json
import re
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Iterable

from .timeline import Entry, read_jsonl

AGENT_LIB = Path("client_testdrive/system/gui/lib/lib_PINTestDrive.lua")
AGENT_COMPONENTS = (
    Path("client_testdrive/system/gui/components/MainUI/TestDrive/PINTestDrive/PINTestDrive.xml"),
    Path("client_testdrive/system/gui/components/LoginUI/TestDrive/PINTestDriveLogin/PINTestDriveLogin.xml"),
)
CLIENT_GUI_DIRS = (Path("client_patch/Firefall_Game_Files/system/gui"), Path("client"))
SYSTEMS_DIR = Path("UdpHosts/GameServer/Systems")
CONTROLLERS_DIR = Path("UdpHosts/GameServer/Controllers")
ADMIN_DIR = Path("UdpHosts/GameServer/Systems/Admin/Commands")
CALL_ROOTS = ("Player", "Game", "System", "Chat", "Squad", "Vehicle", "Sinvironment", "Component", "Friends", "Platoon",
              "Unlocks", "Market", "Mail", "Paperdoll", "Replay", "Radar", "Inventory", "Tooltip", "Debug", "UI",
              "Input", "Engine", "Callback2")
DEFAULT_SNAPSHOT = ("identity", "position", "vitals", "zone", "abilities", "weapons", "missions", "loadout", "target", "ui")
IGNORED_EVENTS = {"ON_COMPONENT_LOAD", "ON_COMPONENT_UNLOAD"}


def repo_root(start: Path | None = None) -> Path:
    here = (start or Path(__file__)).resolve()
    for parent in [here, *here.parents]:
        if (parent / "UdpHosts").is_dir() and (parent / "Tools").is_dir():
            return parent
    return Path.cwd()


def _read(path: Path) -> str:
    try:
        return path.read_text(encoding="utf-8-sig", errors="replace")
    except OSError:
        return ""


def _files(folder: Path, suffix: str) -> Iterable[Path]:
    if folder.is_dir():
        yield from (p for p in folder.rglob("*" + suffix) if "bin" not in p.parts and "obj" not in p.parts)


# ------------------------------------------------------------------------------------------- universes
def universe_client_ops(root: Path) -> set[str]:
    return set(re.findall(r"^OPS\.([A-Za-z_][A-Za-z0-9_]*)\s*=", _read(root / AGENT_LIB), re.M))


def universe_snapshot_sections(root: Path) -> set[str]:
    return set(re.findall(r"^SNAPSHOT_SECTIONS\.([A-Za-z_][A-Za-z0-9_]*)\s*=", _read(root / AGENT_LIB), re.M))


def universe_client_events(root: Path) -> set[str]:
    names: set[str] = set()
    for rel in AGENT_COMPONENTS:
        names.update(re.findall(r'<Event\s+name="(ON_[A-Z0-9_]+)"', _read(root / rel)))
    return names - IGNORED_EVENTS


def universe_client_api(root: Path, extra_dirs: Iterable[Path] = ()) -> set[str]:
    pattern = re.compile(r"\b(" + "|".join(CALL_ROOTS) + r")\.([A-Z][A-Za-z0-9_]*)\s*\(")
    names: set[str] = set()
    for rel in [*CLIENT_GUI_DIRS, *extra_dirs]:
        folder = rel if rel.is_absolute() else root / rel
        for f in _files(folder, ".lua"):
            if "TestDrive" in f.name:
                continue
            names.update(f"{a}.{b}" for a, b in pattern.findall(_read(f)))
    return names


def universe_server_bus(root: Path) -> set[str]:
    names: set[str] = set()
    for f in _files(root / SYSTEMS_DIR, ".cs"):
        if "TestDrive" in f.parts:
            continue
        names.update(re.findall(r"\b(?:class|struct)\s+([A-Z][A-Za-z0-9]*Event)\b", _read(f)))
    return names


def universe_server_handlers(root: Path) -> set[str]:
    names: set[str] = set()
    for f in _files(root / CONTROLLERS_DIR, ".cs"):
        text = _read(f)
        m = re.search(r"\[Typecode\(([^)]*)\)\]", text)
        if not m:
            continue
        arg = m.group(1).strip()
        if arg.endswith("Ns.Root"):
            typecode = "Root"
        elif arg.endswith("Ns.Character"):
            typecode = "Character"
        elif arg.startswith(("GssCharacterView.", "GssVehicleView.", "GssTurretView.")):
            namespace = arg.split(".")[0].removeprefix("Gss").removesuffix("View")
            typecode = namespace + "." + arg.split(".")[-1]
        else:
            typecode = arg.split(".")[-1]
        for method in re.findall(r"\[MessageID\([^\]]*\)\]\s*(?:\[[^\]]*\]\s*)*public\s+(?:async\s+)?\w+\s+(\w+)\s*\(", text):
            names.add(f"{typecode}.{method}")
    return names


def universe_admin(root: Path) -> tuple[set[str], dict[str, str]]:
    commands: set[str] = set()
    aliases: dict[str, str] = {}
    for f in _files(root / ADMIN_DIR, ".cs"):
        for args in re.findall(r"\[ServerCommand\((.*)\)\]", _read(f)):
            strings = re.findall(r'"((?:[^"\\]|\\.)*)"', args)
            if len(strings) < 3:
                continue
            names = strings[2:]
            commands.add(names[0].lower())
            for n in names:
                aliases[n.lower()] = names[0].lower()
    return commands, aliases


# ------------------------------------------------------------------------------------------- observations
@dataclass
class Category:
    key: str
    title: str
    universe: set[str] | None
    observed: Counter = field(default_factory=Counter)
    where: dict[str, set[str]] = field(default_factory=lambda: defaultdict(set))
    note: str = ""

    def add(self, name: str, scenario: str | None = None, n: int = 1) -> None:
        if not name:
            return
        self.observed[name] += n
        if scenario:
            self.where[name].add(scenario)

    @property
    def covered(self) -> set[str]:
        return set(self.observed) if self.universe is None else set(self.observed) & self.universe

    @property
    def missing(self) -> set[str]:
        return set() if self.universe is None else self.universe - set(self.observed)

    @property
    def unknown(self) -> set[str]:
        return set() if self.universe is None else set(self.observed) - self.universe

    @property
    def percent(self) -> float | None:
        if not self.universe:
            return None
        return round(100.0 * len(self.covered) / len(self.universe), 1)

    def to_json(self) -> dict[str, Any]:
        return {
            "title": self.title,
            "universe_size": None if self.universe is None else len(self.universe),
            "covered": len(self.covered),
            "percent": self.percent,
            "observed": dict(self.observed.most_common()),
            "missing": sorted(self.missing),
            "unknown": sorted(self.unknown),
            "scenarios": {k: sorted(v) for k, v in sorted(self.where.items())},
            "note": self.note,
        }


def _scenario_ranges(run: dict[str, Any]) -> list[tuple[int, int, str]]:
    out = []
    for s in run.get("scenarios", []):
        if s.get("start_seq"):
            out.append((int(s["start_seq"]), int(s.get("end_seq") or 1 << 62), s["id"]))
    return out


def _scenario_of(seq: int, ranges: list[tuple[int, int, str]]) -> str | None:
    for a, b, sid in ranges:
        if a <= seq <= b:
            return sid
    return None


def load_run(run_dir: Path) -> tuple[dict[str, Any], list[Entry]]:
    run_dir = Path(run_dir)
    run = json.loads(_read(run_dir / "run.json") or "{}")
    timeline = run_dir / "timeline.jsonl"
    entries = read_jsonl(timeline) if timeline.is_file() else []
    if not entries:
        for f in sorted((run_dir / "scenarios").glob("*.timeline.jsonl")):
            entries.extend(read_jsonl(f))
        entries.sort(key=lambda e: e.seq)
    return run, entries


def build(run_dirs: Iterable[Path], root: Path | None = None, extra_gui: Iterable[Path] = ()) -> dict[str, Any]:
    root = root or repo_root()
    admin_universe, admin_aliases = universe_admin(root)
    cats = {
        "client.ops": Category("client.ops", "Agent operations", universe_client_ops(root) or None),
        "client.snapshot": Category("client.snapshot", "Client snapshot sections", universe_snapshot_sections(root) or None),
        "client.api": Category("client.api", "Client Lua API functions called",
                               universe_client_api(root, extra_gui) or None,
                               note="universe = functions referenced by first-party UI Lua in the client patch"
                                    " (pass --client-gui <extracted system/gui> for the full client)"),
        "client.events": Category("client.events", "Client game events observed", universe_client_events(root) or None),
        "server.bus": Category("server.bus", "Server EventBus events observed", universe_server_bus(root) or None),
        "server.handlers": Category("server.handlers", "Client commands handled by the server (c2s)",
                                    universe_server_handlers(root) or None,
                                    note="labels follow the wire tap: namespace-qualified view routes plus method;"
                                         " legacy ambiguous labels remain unknown"),
        "server.unhandled": Category("server.unhandled", "Client commands with no server handler (c2s)", None,
                                     note="every entry here is a protocol gap seen with the real client"),
        "server.admin": Category("server.admin", "Admin fixtures used", admin_universe or None),
        "wire.s2c": Category("wire.s2c", "Server-to-client messages and views observed", None),
        "features": Category("features", "Features covered by passing scenarios", None),
    }
    runs_meta = []
    scenario_status: dict[str, Counter] = defaultdict(Counter)
    checks = Counter()
    agreements: dict[str, Counter] = defaultdict(Counter)

    for run_dir in run_dirs:
        run, entries = load_run(run_dir)
        ranges = _scenario_ranges(run)
        runs_meta.append({"dir": str(run_dir), "status": run.get("status"), "started": run.get("started_utc"),
                          "counts": run.get("counts"), "entries": len(entries)})
        for s in run.get("scenarios", []):
            scenario_status[s["id"]][s["status"]] += 1
            for c in s.get("checks", []):
                checks["ok" if c.get("ok") else "failed"] += 1
                if c.get("kind") == "agree":
                    agreements[c.get("name", "?")]["ok" if c.get("ok") else "failed"] += 1
            if s.get("status") == "PASS":
                sample = any((n.get("data") or {}).get("sample") is True for n in s.get("notes", []))
                for feature in s.get("covers", []):
                    if sample and feature.startswith("all."):
                        feature = "sampled." + feature[4:]
                    cats["features"].add(feature, s["id"])
        for e in entries:
            sid = _scenario_of(e.seq, ranges)
            kind = e.kind
            if kind == "cmd:queued":
                op = e.get("op") or ""
                cats["client.ops"].add(op, sid)
                args = e.get("args") or {}
                if op == "call":
                    cats["client.api"].add(str(args.get("fn") or ""), sid)
                elif op == "calls":
                    calls = args.get("calls") or []
                    if isinstance(calls, dict):
                        calls = list(calls.values())
                    for c in calls:
                        if isinstance(c, dict):
                            cats["client.api"].add(str(c.get("fn") or ""), sid)
                elif op == "snapshot":
                    sections = args.get("sections") or list(DEFAULT_SNAPSHOT)
                    if isinstance(sections, dict):
                        sections = list(sections.values())
                    for section in sections:
                        cats["client.snapshot"].add(str(section), sid)
            elif kind.startswith("event:") and e.src == "client":
                name = kind[6:]
                n = e.get("n") or 1
                cats["client.events"].add(name, sid, int(n) if isinstance(n, (int, float)) else 1)
            elif kind.startswith("bus:"):
                cats["server.bus"].add(kind[4:], sid)
            elif kind.startswith("c2s:"):
                name = kind[4:]
                if e.get("handled") is False:
                    cats["server.unhandled"].add(name, sid)
                elif not name.startswith("Matrix."):
                    cats["server.handlers"].add(name, sid)
            elif kind.startswith("s2c:"):
                cats["wire.s2c"].add(kind[4:], sid)
            elif kind == "fixture:admin":
                command = str(e.get("command") or "").strip().split(" ")[0].lower()
                cats["server.admin"].add(admin_aliases.get(command, command), sid)

    return {
        "schema_version": 1,
        "generated_utc": datetime.now(timezone.utc).isoformat(),
        "root": str(root),
        "runs": runs_meta,
        "scenarios": {k: dict(v) for k, v in sorted(scenario_status.items())},
        "checks": dict(checks),
        "agreements": {k: dict(v) for k, v in sorted(agreements.items())},
        "categories": {k: c.to_json() for k, c in cats.items()},
    }


def render(cov: dict[str, Any], max_list: int = 400) -> str:
    cats = cov["categories"]
    lines = [
        "# TestDrive coverage",
        "",
        f"Generated {cov['generated_utc']} from {len(cov['runs'])} run(s). Universes are read from the sources; "
        "observations from the runs' unified client/server timelines. Regenerate with "
        "`python -m Tools.testdrive coverage <run dirs...>`.",
        "",
        "| Area | Covered | Universe | % |",
        "|---|---|---|---|",
    ]
    for key, c in cats.items():
        size = c["universe_size"]
        pct = "" if c["percent"] is None else f"{c['percent']}%"
        lines.append(f"| {c['title']} (`{key}`) | {c['covered']} | {'—' if size is None else size} | {pct} |")
    lines += ["", "## Runs", "", "| Run | Status | Counts | Timeline entries |", "|---|---|---|---|"]
    for r in cov["runs"]:
        counts = ", ".join(f"{k} {v}" for k, v in (r.get("counts") or {}).items() if v)
        lines.append(f"| `{Path(r['dir']).name}` | {r.get('status')} | {counts} | {r.get('entries')} |")
    lines += ["", "## Scenarios", "", "| Scenario | Results |", "|---|---|"]
    for sid, counts in cov["scenarios"].items():
        lines.append(f"| `{sid}` | " + ", ".join(f"{k} {v}" for k, v in counts.items()) + " |")
    if cov["agreements"]:
        lines += ["", "## Client/server agreement checks", "", "| Check | Agreed | Disagreed |", "|---|---|---|"]
        for name, counts in cov["agreements"].items():
            lines.append(f"| {name} | {counts.get('ok', 0)} | {counts.get('failed', 0)} |")
    for key, c in cats.items():
        lines += ["", f"## {c['title']} (`{key}`)", ""]
        if c.get("note"):
            lines += [f"_{c['note']}_", ""]
        observed = c["observed"]
        if observed:
            lines.append("Covered: " + ", ".join(f"`{k}`×{v}" for k, v in list(observed.items())[:max_list]))
        else:
            lines.append("Covered: none")
        if c["missing"]:
            lines += ["", f"Not covered ({len(c['missing'])}): " + ", ".join(f"`{k}`" for k in c["missing"][:max_list])
                      + (" …" if len(c["missing"]) > max_list else "")]
        if c["unknown"]:
            lines += ["", f"Observed but not in the universe ({len(c['unknown'])}, source drift?): "
                      + ", ".join(f"`{k}`" for k in c["unknown"][:max_list])]
    lines.append("")
    return "\n".join(lines)


def check_thresholds(cov: dict[str, Any], minimums: dict[str, float]) -> list[str]:
    problems = []
    for key, minimum in minimums.items():
        cat = cov["categories"].get(key)
        if cat is None:
            problems.append(f"unknown coverage area '{key}'")
        elif cat["percent"] is None:
            problems.append(f"{key}: no universe to compute a percentage")
        elif cat["percent"] < minimum:
            problems.append(f"{key}: {cat['percent']}% < required {minimum}%")
    return problems


def write(cov: dict[str, Any], out_md: Path, out_json: Path | None = None) -> None:
    out_md.parent.mkdir(parents=True, exist_ok=True)
    out_md.write_text(render(cov), encoding="utf-8")
    if out_json:
        out_json.write_text(json.dumps(cov, indent=2, ensure_ascii=False), encoding="utf-8")

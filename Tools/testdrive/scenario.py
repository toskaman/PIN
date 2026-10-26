"""Scenario registry and runner.

A scenario is a function taking a :class:`~.session.Tandem`::

    @scenario("tandem.position", "Client and server agree on the character position",
              tags=("tandem", "smoke"), covers=("movement",))
    def position(td):
        client = td.call1("Player.GetPosition")
        server = td.server_snapshot()["position"]
        td.agree("position", client, server, tolerance=2.0)

Results: PASS (every check held), FAIL (a check or requirement failed, or something expected never
arrived), ERROR (the scenario or the hub broke), SKIP (not applicable), BLOCKED (prerequisite missing).
Each run directory holds ``run.json``, ``report.md``, ``junit.xml``, ``timeline.jsonl`` (the whole session)
and, per scenario, ``scenarios/<id>.json`` plus ``scenarios/<id>.timeline.jsonl`` (its slice).
"""
from __future__ import annotations

import fnmatch
import importlib
import importlib.util
import json
import platform
import sys
import time
import traceback
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Callable, Iterable

from .hub import ClientCommandError, Hub, HubError
from .session import (ScenarioBlocked, ScenarioFailed, ScenarioSkipped, Tandem, find_agent, wait_world_session)
from .timeline import Tail, TimelineTimeout, write_jsonl

SCHEMA_VERSION = 1
REQUIRES = ("hub", "agent", "world")
STATUS_ORDER = ("PASS", "FAIL", "ERROR", "BLOCKED", "SKIP")


@dataclass
class ScenarioDef:
    id: str
    title: str
    fn: Callable[[Tandem], Any]
    tags: tuple[str, ...] = ()
    requires: str = "world"
    covers: tuple[str, ...] = ()
    timeout: float = 120.0
    module: str = ""

    def to_json(self) -> dict[str, Any]:
        return {"id": self.id, "title": self.title, "tags": list(self.tags), "requires": self.requires,
                "covers": list(self.covers), "timeout": self.timeout, "module": self.module}


REGISTRY: dict[str, ScenarioDef] = {}


def scenario(id: str, title: str = "", tags: Iterable[str] = (), requires: str = "world", covers: Iterable[str] = (),
             timeout: float = 120.0) -> Callable[[Callable[[Tandem], Any]], Callable[[Tandem], Any]]:
    if requires not in REQUIRES:
        raise ValueError(f"requires must be one of {REQUIRES}")

    def register(fn: Callable[[Tandem], Any]) -> Callable[[Tandem], Any]:
        doc = (fn.__doc__ or "").strip().splitlines()
        REGISTRY[id] = ScenarioDef(id, title or (doc[0] if doc else id), fn, tuple(tags), requires, tuple(covers),
                                   timeout, getattr(fn, "__module__", ""))
        return fn

    return register


def load_builtin() -> None:
    from . import scenarios  # noqa: F401 - importing registers them

    for name in scenarios.MODULES:
        importlib.import_module(f"{scenarios.__name__}.{name}")


def load_file(path: Path) -> None:
    """Loads extra scenarios from a .py file (or every .py in a directory)."""
    path = Path(path)
    files = sorted(path.glob("*.py")) if path.is_dir() else [path]
    for f in files:
        if f.name.startswith("_"):
            continue
        spec = importlib.util.spec_from_file_location(f"pintd_user_{f.stem}", f)
        if spec is None or spec.loader is None:
            raise ImportError(f"cannot load scenarios from {f}")
        module = importlib.util.module_from_spec(spec)
        sys.modules[spec.name] = module
        spec.loader.exec_module(module)


def select(patterns: Iterable[str] = (), tags: Iterable[str] = (), exclude_tags: Iterable[str] = ()) -> list[ScenarioDef]:
    patterns, tags, exclude_tags = list(patterns or ()), set(tags or ()), set(exclude_tags or ())
    chosen = []
    # Disruptive scenarios (death, UI reload) run last so they cannot leave the character unready for the others.
    late = {"destructive", "slow"}
    for d in sorted(REGISTRY.values(), key=lambda d: (bool(late & set(d.tags)), d.id)):
        if patterns and not any(fnmatch.fnmatchcase(d.id, p) for p in patterns):
            continue
        if tags and not tags & set(d.tags):
            continue
        if exclude_tags & set(d.tags) and not (patterns and any(d.id == p for p in patterns)):
            continue
        chosen.append(d)
    return chosen


@dataclass
class ScenarioResult:
    id: str
    title: str
    status: str
    reason: str = ""
    started_utc: str = ""
    duration_s: float = 0.0
    start_seq: int = 0
    end_seq: int = 0
    checks: list[dict[str, Any]] = field(default_factory=list)
    notes: list[dict[str, Any]] = field(default_factory=list)
    client_ops: list[dict[str, Any]] = field(default_factory=list)
    covers: list[str] = field(default_factory=list)
    tags: list[str] = field(default_factory=list)
    traceback: str = ""
    timeline_file: str = ""

    def to_json(self) -> dict[str, Any]:
        return dict(self.__dict__)


class Runner:
    def __init__(self, hub: Hub, out_dir: Path, client_target: str | None = None, player: str = "*",
                 params: dict[str, Any] | None = None, connect_timeout: float = 60.0, fail_fast: bool = False,
                 log: Callable[[str], None] = print, precheck: Callable[[], None] | None = None):
        self.hub = hub
        self.out_dir = Path(out_dir)
        self.client_target = client_target
        self.player = player
        self.params = dict(params or {})
        self.connect_timeout = connect_timeout
        self.fail_fast = fail_fast
        self.log = log
        self.precheck = precheck or (lambda: None)
        self.tail: Tail | None = None
        self.session: dict[str, Any] = {}

    # ---------------------------------------------------------------- prerequisites
    def _prepare(self, d: ScenarioDef) -> tuple[str, str, str | None, str | None]:
        self.precheck()
        if d.requires == "hub":
            return self.client_target or "*", self.player, None, None
        if d.requires == "agent":
            if self.client_target and self.client_target != "*":
                return self.client_target, self.player, None, None
            deadline = time.monotonic() + self.connect_timeout
            while True:
                agent = find_agent(self.hub, "MainUI") or find_agent(self.hub)
                if agent:
                    return f"agent:{agent['id']}", self.player, agent.get("char_guid"), agent.get("char_name")
                self.precheck()
                if time.monotonic() > deadline:
                    raise ScenarioBlocked(f"no TestDrive client agent connected after {self.connect_timeout:.0f}s "
                                          "(client started with --testdrive? agent installed?)")
                time.sleep(1.0)
        target, player, guid, name = wait_world_session(self.hub, self.connect_timeout, self.client_target, self.player,
                                                        on_wait=lambda _status: self.precheck())
        return target, player, guid, name

    # ---------------------------------------------------------------- run
    def run(self, defs: list[ScenarioDef]) -> dict[str, Any]:
        self.out_dir.mkdir(parents=True, exist_ok=True)
        (self.out_dir / "scenarios").mkdir(exist_ok=True)
        started = datetime.now(timezone.utc)
        status = self.hub.status()
        self.tail = Tail(self.hub, since=max(0, int(status.get("timeline_seq", 0))), spill=self.out_dir / "timeline.spill.jsonl")
        self.session = {
            "hub_url": self.hub.url,
            "hub_version": status.get("version"),
            "hub_started": status.get("started"),
            "wiretap": status.get("wiretap"),
            "agents_at_start": status.get("agents"),
            "players_at_start": status.get("players"),
            "first_seq": self.tail.cursor,
        }
        results: list[ScenarioResult] = []
        run_mark = self.hub.mark("run:start", {"scenarios": [d.id for d in defs]})
        self.log(f"TestDrive run: {len(defs)} scenario(s) against {self.hub.url} -> {self.out_dir}")
        for d in defs:
            result = self._run_one(d)
            results.append(result)
            if self.fail_fast and result.status in ("FAIL", "ERROR"):
                self.log("fail-fast: stopping after " + d.id)
                break
        end = self.hub.mark("run:end", {"counts": _counts(results)})
        self.tail.poll()
        whole = write_jsonl(self.out_dir / "timeline.jsonl", self.tail.iter_all())
        if self.tail.spill is not None and self.tail.spill.is_file():
            try:
                self.tail.spill.unlink()  # its entries are in timeline.jsonl now
            except OSError:
                pass
        summary = {
            "schema_version": SCHEMA_VERSION,
            "tool": "pin-testdrive",
            "started_utc": started.isoformat(),
            "finished_utc": datetime.now(timezone.utc).isoformat(),
            "host": platform.node(),
            "python": platform.python_version(),
            "session": {**self.session, "last_seq": int(end.get("seq", 0)), "run_start_seq": int(run_mark.get("seq", 0)),
                        "timeline_entries": whole, "timeline_truncated": bool(self.tail.truncated)},
            "params": self.params,
            "counts": _counts(results),
            "status": overall_status(results),
            "scenarios": [r.to_json() for r in results],
            "definitions": [d.to_json() for d in defs],
        }
        (self.out_dir / "run.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False, default=str), encoding="utf-8")
        (self.out_dir / "report.md").write_text(render_report(summary), encoding="utf-8")
        write_junit(self.out_dir / "junit.xml", summary)
        self.log(f"result: {summary['status']}  {summary['counts']}")
        return summary

    def _run_one(self, d: ScenarioDef) -> ScenarioResult:
        assert self.tail is not None
        self.log(f"- {d.id}: {d.title}")
        result = ScenarioResult(d.id, d.title, "ERROR", started_utc=datetime.now(timezone.utc).isoformat(),
                                covers=list(d.covers), tags=list(d.tags))
        t0 = time.monotonic()
        td: Tandem | None = None
        try:
            target, player, guid, name = self._prepare(d)
            own = self.params.get(d.id)
            td = Tandem(self.hub, self.tail, target, player, _globals(self.params) | (own if isinstance(own, dict) else {}),
                        deadline=time.monotonic() + d.timeout, log=self.log)
            td.character_guid, td.character_name = guid, name
            td.progress_file = self.out_dir / "scenarios" / f"{_safe(d.id)}.progress.jsonl"
            result.start_seq = td.mark(f"scenario:{d.id}:start")
            td.tail.poll()
            d.fn(td)
            if td.failed:
                failed = [c.name for c in td.checks if not c.ok]
                result.status, result.reason = "FAIL", "failed checks: " + ", ".join(failed)
            elif not td.checks:
                result.status, result.reason = "FAIL", "scenario recorded no checks"
            else:
                result.status = "PASS"
        except ScenarioSkipped as exc:
            result.status, result.reason = "SKIP", str(exc)
        except ScenarioBlocked as exc:
            result.status, result.reason = "BLOCKED", str(exc)
        except (ScenarioFailed, TimelineTimeout) as exc:
            result.status, result.reason = "FAIL", str(exc)
        except ClientCommandError as exc:
            result.status = "FAIL"
            result.reason = str(exc)
            result.traceback = traceback.format_exc(limit=6)
        except HubError as exc:
            result.status, result.reason = "ERROR", str(exc)
            result.traceback = traceback.format_exc(limit=6)
        except Exception as exc:  # noqa: BLE001 - a broken scenario must not stop the run
            result.status, result.reason = "ERROR", f"{type(exc).__name__}: {exc}"
            result.traceback = traceback.format_exc(limit=8)
        finally:
            result.duration_s = round(time.monotonic() - t0, 3)
            if td is not None:
                result.checks = [c.to_json() for c in td.checks]
                result.notes = td.notes
                result.client_ops = td.client_ops
                try:
                    result.end_seq = int(self.hub.mark(f"scenario:{d.id}:end", {"status": result.status}).get("seq", 0))
                    self.tail.poll()
                except HubError:
                    result.end_seq = self.tail.last_seq
                if result.start_seq:
                    rel = Path("scenarios") / f"{_safe(d.id)}.timeline.jsonl"
                    write_jsonl(self.out_dir / rel, self.tail.iter_between(result.start_seq, result.end_seq or self.tail.last_seq))
                    result.timeline_file = rel.as_posix()
            (self.out_dir / "scenarios" / f"{_safe(d.id)}.json").write_text(
                json.dumps(result.to_json(), indent=2, ensure_ascii=False, default=str), encoding="utf-8")
        self.log(f"  => {result.status}" + (f": {result.reason}" if result.reason else "") + f" ({result.duration_s:.1f}s)")
        return result


def _globals(params: dict[str, Any]) -> dict[str, Any]:
    return {k: v for k, v in params.items() if not isinstance(v, dict)}


def _safe(name: str) -> str:
    return "".join(c if c.isalnum() or c in "._-" else "_" for c in name)


def _counts(results: Iterable[ScenarioResult | dict[str, Any]]) -> dict[str, int]:
    counts = {s: 0 for s in STATUS_ORDER}
    for r in results:
        status = r["status"] if isinstance(r, dict) else r.status
        counts[status] = counts.get(status, 0) + 1
    return counts


def overall_status(results: Iterable[ScenarioResult | dict[str, Any]]) -> str:
    counts = _counts(results)
    if counts.get("ERROR"):
        return "ERROR"
    if counts.get("FAIL"):
        return "FAIL"
    if counts.get("PASS"):
        return "PASS" if not counts.get("BLOCKED") else "PARTIAL"
    return "BLOCKED" if counts.get("BLOCKED") else "EMPTY"


# ------------------------------------------------------------------------------------------- reports
def render_report(summary: dict[str, Any]) -> str:
    s = summary.get("session", {})
    lines = [
        "# TestDrive run report",
        "",
        f"- Status: **{summary.get('status')}**  " + "  ".join(f"{k} {v}" for k, v in summary.get("counts", {}).items() if v),
        f"- Started: {summary.get('started_utc')}  Finished: {summary.get('finished_utc')}",
        f"- Hub: {s.get('hub_url')} (v{s.get('hub_version')}), timeline seq {s.get('first_seq')} → {s.get('last_seq')}"
        f" ({s.get('timeline_entries')} entries{', TRUNCATED' if s.get('timeline_truncated') else ''})",
        "",
        "| Scenario | Status | Checks | Time | Reason |",
        "|---|---|---|---|---|",
    ]
    for r in summary.get("scenarios", []):
        checks = r.get("checks", [])
        ok = sum(1 for c in checks if c.get("ok"))
        reason = (r.get("reason") or "").replace("|", "\\|").replace("\n", " ")
        lines.append(f"| `{r['id']}` | {r['status']} | {ok}/{len(checks)} | {r.get('duration_s', 0):.1f}s | {reason[:160]} |")
    for r in summary.get("scenarios", []):
        lines += ["", f"## {r['id']} — {r['status']}", "", r.get("title", "")]
        if r.get("reason"):
            lines += ["", f"> {r['reason']}"]
        if r.get("checks"):
            lines += ["", "| | Check | Detail | Seq |", "|---|---|---|---|"]
            for c in r["checks"]:
                detail = str(c.get("detail", "")).replace("|", "\\|").replace("\n", " ")
                lines.append(f"| {'✅' if c.get('ok') else '❌'} | {c.get('name')} | {detail[:200]} | {c.get('seq') or ''} |")
        for n in r.get("notes", []):
            lines.append(f"- note: {n.get('text')}")
        if r.get("timeline_file"):
            lines.append(f"- timeline: `{r['timeline_file']}` (seq {r.get('start_seq')}–{r.get('end_seq')})")
        if r.get("traceback"):
            lines += ["", "```", r["traceback"].rstrip(), "```"]
    lines.append("")
    return "\n".join(lines)


def write_junit(path: Path, summary: dict[str, Any]) -> None:
    results = summary.get("scenarios", [])
    counts = summary.get("counts", {})
    suite = ET.Element("testsuite", name="pin-testdrive", tests=str(len(results)),
                       failures=str(counts.get("FAIL", 0)), errors=str(counts.get("ERROR", 0)),
                       skipped=str(counts.get("SKIP", 0) + counts.get("BLOCKED", 0)),
                       timestamp=summary.get("started_utc", ""))
    for r in results:
        case = ET.SubElement(suite, "testcase", classname="testdrive", name=r["id"], time=str(r.get("duration_s", 0)))
        if r["status"] == "FAIL":
            ET.SubElement(case, "failure", message=r.get("reason", "")[:500]).text = json.dumps(
                [c for c in r.get("checks", []) if not c.get("ok")], indent=1, default=str)[:20000]
        elif r["status"] == "ERROR":
            ET.SubElement(case, "error", message=r.get("reason", "")[:500]).text = r.get("traceback", "")
        elif r["status"] in ("SKIP", "BLOCKED"):
            ET.SubElement(case, "skipped", message=f"{r['status']}: {r.get('reason', '')}"[:500])
    ET.ElementTree(suite).write(path, encoding="utf-8", xml_declaration=True)

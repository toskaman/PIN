"""Command line: ``python -m Tools.testdrive <command>`` (run from the repository root)."""
from __future__ import annotations

import argparse
import json
import sys
import time
from datetime import datetime
from pathlib import Path
from typing import Any

from . import coverage as cov
from .hub import ClientCommandError, Hub, HubError
from .launcher import LaunchError, Stack, default_root
from .scenario import REGISTRY, Runner, load_builtin, load_file, select
from .resources import CpuLoadGuard
from .scenarios import DEFAULT_EXCLUDED_TAGS
from .session import ScenarioBlocked, wait_world_session

ROOT = default_root()
RUNS_DIR = ROOT / "Tools" / "testdrive" / "runs"


def _parse_value(text: str) -> Any:
    try:
        return json.loads(text)
    except ValueError:
        return text


def parse_params(items: list[str]) -> dict[str, Any]:
    """``--param key=value`` (global) or ``--param scenario.id.key=value`` (one scenario; the last dot separates)."""
    params: dict[str, Any] = {}
    for item in items or []:
        if "=" not in item:
            raise SystemExit(f"--param expects key=value, got {item!r}")
        key, value = item.split("=", 1)
        parsed = _parse_value(value)
        if key in REGISTRY:
            raise SystemExit(f"--param {item!r}: name a setting, e.g. {key}.tolerance=2")
        if "." not in key:
            params[key] = parsed
            continue
        scenario_id, name = key.rsplit(".", 1)
        if scenario_id in REGISTRY:
            params.setdefault(scenario_id, {})[name] = parsed
        else:
            params[key] = parsed
    return params


def hub_from(args: argparse.Namespace) -> Hub:
    return Hub.discover(args.url, args.token, timeout=args.http_timeout)


def cmd_status(args: argparse.Namespace) -> int:
    hub = hub_from(args)
    status = hub.status()
    if args.json:
        print(json.dumps(status, indent=2))
        return 0
    print(f"hub {hub.url}  v{status.get('version')}  timeline seq {status.get('timeline_seq')}  "
          f"pending client commands {status.get('pending_client_commands')}")
    wire = status.get("wiretap") or {}
    print(f"wiretap enabled={wire.get('enabled')} detail={wire.get('detail')}")
    for s in status.get("shards", []):
        print(f"shard zone {s.get('zone_id')} instance {s.get('instance')} clients {s.get('clients')}")
    for p in status.get("players", []):
        print(f"player {p.get('name')} guid {p.get('character_guid')} {p.get('status')} zone {p.get('zone_id')}")
    for a in status.get("agents", []):
        print(f"agent {a.get('id')} {a.get('uiset')} char {a.get('char_name')} ({a.get('char_guid')}) "
              f"idle {a.get('idle_ms')} ms offset {a.get('clock_offset_ms')}")
    if not status.get("agents"):
        print("no client agent connected")
    return 0


def cmd_list(args: argparse.Namespace) -> int:
    load_builtin()
    for path in args.scenarios_from or []:
        load_file(Path(path))
    for d in select(args.patterns, args.tag, ()):
        default = "" if not set(d.tags) & set(DEFAULT_EXCLUDED_TAGS) else "  (opt-in)"
        print(f"{d.id:28} [{','.join(d.tags)}] needs {d.requires:5} {d.title}{default}")
    return 0


def cmd_client(args: argparse.Namespace) -> int:
    hub = hub_from(args)
    payload = json.loads(args.args) if args.args else {}
    try:
        value = hub.call_client(args.op, payload, args.target, args.timeout)
    except ClientCommandError as exc:
        print(f"FAILED: {exc.error}", file=sys.stderr)
        return 1
    print(json.dumps(value, indent=2, ensure_ascii=False))
    return 0


def cmd_call(args: argparse.Namespace) -> int:
    hub = hub_from(args)
    try:
        value = hub.call_client("call", {"fn": args.fn, "args": [_parse_value(a) for a in args.fn_args]}, args.target,
                                args.timeout)
    except ClientCommandError as exc:
        print(f"FAILED: {exc.error}", file=sys.stderr)
        return 1
    print(json.dumps(value, indent=2, ensure_ascii=False))
    return 0


def cmd_snapshot(args: argparse.Namespace) -> int:
    hub = hub_from(args)
    out: dict[str, Any] = {"server": hub.snapshot(args.player, args.include)}
    if args.client:
        try:
            out["client"] = hub.call_client("snapshot", {"sections": args.include} if args.include else {}, args.target, 30)
        except ClientCommandError as exc:
            out["client_error"] = exc.error
    print(json.dumps(out, indent=2, ensure_ascii=False))
    return 0


def cmd_admin(args: argparse.Namespace) -> int:
    hub = hub_from(args)
    results = hub.admin(args.player, *args.commands)
    print(json.dumps(results, indent=2))
    return 0 if all(r.get("ok") for r in results) else 1


def cmd_tail(args: argparse.Namespace) -> int:
    hub = hub_from(args)
    since = args.since if args.since is not None else max(0, int(hub.status().get("timeline_seq", 0)) - args.back)
    cursor = since
    deadline = time.monotonic() + args.seconds if args.seconds else None
    try:
        while deadline is None or time.monotonic() < deadline:
            page = hub.timeline(since=cursor, limit=1000, src=args.src, kind=args.kind, wait_ms=5000)
            for e in page.get("entries", []):
                if args.json:
                    print(json.dumps(e, ensure_ascii=False))
                else:
                    data = json.dumps(e.get("data"), ensure_ascii=False, default=str) if e.get("data") is not None else ""
                    print(f"{e['seq']:>8} {e.get('mono', 0):>11.1f} {e.get('src', ''):7} {e.get('kind', ''):40} "
                          f"{data[:args.width]}")
            cursor = max(cursor, int(page.get("next", cursor)))
    except KeyboardInterrupt:
        pass
    return 0


def cmd_run(args: argparse.Namespace) -> int:
    load_builtin()
    for path in args.scenarios_from or []:
        load_file(Path(path))
    excluded = () if args.all else tuple(t for t in DEFAULT_EXCLUDED_TAGS if t not in (args.tag or []))
    defs = select(args.patterns, args.tag, excluded)
    if not defs:
        print("no scenario selected (see: python -m Tools.testdrive list)", file=sys.stderr)
        return 2
    params = parse_params(args.param)
    out_dir = Path(args.out) if args.out else RUNS_DIR / datetime.now().strftime("%Y%m%dT%H%M%S")
    stack = None
    relays: list = []
    try:
        if args.launch and args.relay:
            # Round 29: every client (the primary and dungeon.multi's second one) goes through two multi-client UDP
            # relays (Matrix 26000->25000, game 26001->25001) advertised to the clients by PIN_PUBLIC_*_PORT; they
            # start without impairment and scenarios set it with hub.set_lag (shared-instance lag).
            from .network_impairment import UdpImpairmentProxy
            for listen, upstream in ((26000, 25000), (26001, 25001)):
                proxy = UdpImpairmentProxy("127.0.0.1", upstream, listen_port=listen, multi_client=True, seed=29)
                proxy.start()
                relays.append(proxy)
        if args.launch:
            stack = Stack(ROOT, port=args.port, config=args.config, wiretap=not args.no_wiretap,
                          firefall=Path(args.firefall) if args.firefall else None,
                          queue=None if args.no_queue else args.queue, artifacts=out_dir / "processes",
                          client_args=tuple(args.client_arg or ()),
                          client_background=args.client_background,
                          extra_env={"PIN_PUBLIC_MATRIX_PORT": "26000", "PIN_PUBLIC_GAMESERVER_PORT": "26001"} if relays else {})
            hub = stack.start_servers(args.server_timeout)
            if not args.no_client:
                stack.start_client()
        else:
            hub = hub_from(args)
            if not hub.alive():
                print(f"TestDrive hub not reachable at {hub.url}. Start the GameServer with PIN_TESTDRIVE_ENABLE=1 "
                      "(and PIN_TESTDRIVE_TOKEN) or use --launch.", file=sys.stderr)
                return 3
            hub.status()  # validates the token
        restarts = {"n": 0, "log": []}

        silent = {"since": None}

        def client_hung() -> str | None:
            """The client process runs but its agent stopped syncing (2026-10-04: frozen by a 7546-entry
            inventory): after --client-hang-s of silence while a character is still in the world, it is hung."""
            if stack is None or args.no_client or args.client_hang_s <= 0 or stack.client_failure():
                return None
            try:
                status = hub.status()
            except HubError:
                return None
            fresh = [a for a in status.get("agents") or [] if (a.get("idle_ms") or 0) < 30000]
            if fresh or not status.get("players"):
                silent["since"] = None
                return None
            silent["since"] = silent["since"] or time.monotonic()
            quiet = time.monotonic() - silent["since"]
            return f"client not responding for {quiet:.0f}s (process alive, agent silent)" if quiet > args.client_hang_s else None

        def precheck() -> None:
            if stack is not None and not args.no_client and getattr(hub, "recycle_client", None):
                # A scenario asked for a fresh client (e.g. after cycling every battleframe, the client's
                # elite-level cache errors made each inventory event cost seconds and stalled the next sweep).
                reason = hub.recycle_client
                hub.recycle_client = None
                print(f"recycling the client: {reason}", file=sys.stderr)
                try:
                    hub.mark("client:recycle", {"reason": reason})
                except HubError:
                    pass
                stack.restart_client()
                wait_world_session(hub, max(args.world_timeout, 180), args.target, args.player)
                return
            failure = stack.client_failure() if stack is not None else None
            hung = None if failure else client_hung()
            if hung and restarts["n"] < args.client_restarts:
                failure = hung
                silent["since"] = None
            if not failure and stack is not None and not args.no_client and args.client_memory_mb > 0:
                memory = stack.client_memory_mb()
                if memory and memory > args.client_memory_mb:
                    # 32-bit client close to its address-space limit: restart it cleanly between scenarios
                    # rather than letting it die in the middle of the next one.
                    print(f"client uses {memory:.0f} MB (> {args.client_memory_mb} MB): restarting it", file=sys.stderr)
                    try:
                        hub.mark("client:recycle", {"memory_mb": round(memory)})
                    except HubError:
                        pass
                    stack.restart_client()
                    wait_world_session(hub, max(args.world_timeout, 180), args.target, args.player)
                    return
            if not failure:
                return
            if args.no_client or restarts["n"] >= args.client_restarts:
                raise ScenarioBlocked(failure)
            # The client crashed: keep its log, relaunch it and wait until it is back in the world.
            restarts["n"] += 1
            restarts["log"].append(failure)
            print(f"client crashed ({failure[:200]}); relaunching ({restarts['n']}/{args.client_restarts})",
                  file=sys.stderr)
            try:
                hub.mark("client:crash", {"reason": failure[:2000], "restart": restarts["n"]})
            except HubError:
                pass
            stack.restart_client()
            restarts["log"][-1] += f" (log: processes/{getattr(stack, 'last_client_log', 'client.stdout.log')})"
            try:
                wait_world_session(hub, max(args.world_timeout, 180), args.target, args.player)
            except ScenarioBlocked as exc:
                raise ScenarioBlocked(f"{failure}; relaunch failed: {exc}") from exc

        low_fps = {"n": 0}
        cpu_guard = CpuLoadGuard(args.client_cpu_percent, args.client_cpu_seconds)

        def service_client(force: str | None = None) -> str | None:
            """Round 25: health check a long scenario can call between its batches (a 4 h sweep is one scenario, so the
            between-scenario recycling never ran and the 2026-10-19 item sweep froze the client). Restarts the client
            when it is gone, hung, too big (--client-memory-mb), too slow (--client-min-fps three checks in a row) or
            when the scenario asks (force), waits until it is back in the world and returns why; None otherwise."""
            if stack is None or args.no_client:
                return None
            before = getattr(stack, "crashes", 0)
            if force:
                hub.recycle_client = force
            else:
                if args.client_min_fps > 0:
                    fps = stack.client_vitals().get("fps")
                    low_fps["n"] = low_fps["n"] + 1 if fps is not None and fps < args.client_min_fps else 0
                    if low_fps["n"] >= 3:
                        hub.recycle_client = f"client at {fps:.1f} fps (< {args.client_min_fps})"
                        low_fps["n"] = 0
                if args.client_cpu_percent > 0 and args.client_cpu_seconds > 0:
                    cpu_percent = stack.client_cpu_percent()
                    if cpu_guard.observe(cpu_percent):
                        hub.recycle_client = (f"client CPU at {cpu_percent:.1f}% of machine capacity for "
                                              f">= {args.client_cpu_seconds:.0f}s")
            reason = getattr(hub, "recycle_client", None)
            precheck()
            if getattr(stack, "crashes", 0) != before:
                return reason or "client restarted (crash, hang or memory)"
            return None

        def restart_stack(reason: str = "server restart") -> str | None:
            """Round 27: full server restart for dungeon.matrix SERVER_RESTART (only with --launch); waits until the
            relaunched client is back in the world and returns what happened, None when it cannot restart."""
            if stack is None or args.no_client:
                return None
            print(f"restarting the servers: {reason}", file=sys.stderr)
            try:
                hub.mark("server:restart", {"reason": reason})
            except HubError:
                pass
            stack.restart_servers()
            wait_world_session(hub, max(args.world_timeout, 240), args.target, args.player)
            return f"servers and client restarted ({reason})"

        def add_client(label: str, account: str, password: str, character: str) -> str | None:
            """Round 29 (dungeon.multi TWO_PLAYER_RACE): a second real client on its own account/character; waits until
            it is in the world. None when it is in, otherwise why not."""
            if stack is None or args.no_client:
                return "no launched stack (--launch)"
            from .accounts import ensure_character
            try:
                ensure_character(account, password, character)
                stack.start_extra_client(label, account, password, character)
                wait_world_session(hub, max(args.world_timeout, 300), player=character)
            except Exception as exc:  # noqa: BLE001 - reported as NOT_RUN by the scenario
                stack.stop_extra_client(label)
                return str(exc)[:300]
            return None

        hub.add_client = add_client

        def set_lag(delay_ms: float = 0, jitter_ms: float = 0, loss: float = 0) -> list | None:
            """Round 29: impairment of every relayed client, both directions; None without --relay."""
            if not relays:
                return None
            from .network_impairment import ImpairmentProfile
            prof = ImpairmentProfile(delay_ms=delay_ms, jitter_ms=jitter_ms, loss=loss)
            return [r.set_profiles(prof, prof) for r in relays]

        hub.set_lag = set_lag
        hub.relay_status = (lambda: [r.status() for r in relays]) if relays else None
        hub.stop_client = (lambda label: stack.stop_extra_client(label)) if stack is not None else None
        hub.restart_stack = restart_stack
        hub.service_client = service_client
        hub.client_vitals = (lambda: stack.client_vitals()) if stack is not None else None

        if any(d.requires == "world" for d in defs) and args.world_timeout > 0:
            try:
                target, _player, _guid, name = wait_world_session(hub, args.world_timeout, args.target, args.player,
                                                                  on_wait=lambda _status: precheck())
                print(f"in world: {name} ({target})")
            except ScenarioBlocked as exc:
                print(f"warning: {exc}", file=sys.stderr)
        runner = Runner(hub, out_dir, client_target=args.target, player=args.player, params=params,
                        connect_timeout=args.connect_timeout, fail_fast=args.fail_fast, precheck=precheck)
        summary = runner.run(defs)
    except (LaunchError, HubError) as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 3
    finally:
        if stack is not None and not args.keep:
            stack.stop()
        for proxy in relays:
            try:
                proxy.stop()
            except RuntimeError:
                pass
    if stack is not None and restarts["log"]:
        with (out_dir / "report.md").open("a", encoding="utf-8") as handle:
            handle.write("\n## Client crashes (the client was relaunched and the run went on)\n\n")
            for i, why in enumerate(restarts["log"], 1):
                handle.write(f"{i}. {why[-600:]}\n")
    health = audit_process_logs(out_dir / "processes")
    if health:
        with (out_dir / "report.md").open("a", encoding="utf-8") as handle:
            handle.write("\n## Process logs (errors seen while the stack ran)\n\n| Process | Errors | Exceptions | Client asserts | Last error |\n|---|---|---|---|---|\n")
            for name, h in health.items():
                last = (h["last"] or "").replace("|", "\\|")[:160]
                handle.write(f"| {name} | {h['errors']} | {h['exceptions']} | {h['asserts']} | {last} |\n")
        for name, h in health.items():
            print(f"{name}: {h['errors']} errors, {h['exceptions']} exceptions, {h['asserts']} asserts")
    if args.coverage:
        data = cov.build([out_dir], ROOT)
        cov.write(data, out_dir / "coverage.md", out_dir / "coverage.json")
        print(f"coverage: {out_dir / 'coverage.md'}")
    print(f"report: {out_dir / 'report.md'}")
    return {"PASS": 0, "PARTIAL": 1, "FAIL": 1, "BLOCKED": 4, "ERROR": 5, "EMPTY": 4}.get(summary["status"], 1)


def audit_process_logs(folder: Path) -> dict[str, dict[str, Any]]:
    """Counts error lines in the logs of the processes started with --launch (server and client)."""
    out: dict[str, dict[str, Any]] = {}
    if not folder.is_dir():
        return out
    for log in sorted(folder.glob("*.stdout.log")):
        errors = exceptions = asserts = 0
        last = None
        for line in log.read_text(encoding="utf-8", errors="replace").splitlines():
            if "assert() failed" in line:
                asserts += 1
                last = line.strip()
            elif " ERR]" in line or " FTL]" in line or line.startswith("ERROR "):
                errors += 1
                last = line.strip()
            elif "Exception:" in line:
                exceptions += 1
        out[log.name.split(".")[0]] = {"errors": errors, "exceptions": exceptions, "asserts": asserts, "last": last}
    return out


def cmd_coverage(args: argparse.Namespace) -> int:
    runs: list[Path] = []
    for item in args.runs or []:
        path = Path(item)
        if (path / "run.json").is_file():
            runs.append(path)
        elif path.is_dir():
            runs.extend(sorted(p.parent for p in path.glob("*/run.json")))
    if not runs:
        print("no run directories (folders containing run.json) given", file=sys.stderr)
        return 2
    root = Path(args.root) if args.root else ROOT
    data = cov.build(runs, root, [Path(p) for p in args.client_gui or []])
    out = Path(args.out) if args.out else (runs[-1] / "coverage.md" if len(runs) == 1 else ROOT / "TESTDRIVE_COVERAGE.md")
    cov.write(data, out, out.with_suffix(".json"))
    for key, c in data["categories"].items():
        pct = "" if c["percent"] is None else f" ({c['percent']}%)"
        size = "" if c["universe_size"] is None else f"/{c['universe_size']}"
        print(f"{key:18} {c['covered']}{size}{pct}")
    print(f"written: {out}")
    minimums = {}
    for item in args.min or []:
        key, _, value = item.partition("=")
        minimums[key] = float(value)
    problems = cov.check_thresholds(data, minimums)
    for p in problems:
        print("below threshold: " + p, file=sys.stderr)
    return 1 if problems else 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(prog="python -m Tools.testdrive",
                                     description="PIN TestDrive: drive the real client in tandem with the server")
    parser.add_argument("--url", help="hub url (default: PIN_TESTDRIVE_URL, discovery file, http://127.0.0.1:4499)")
    parser.add_argument("--token", help="hub token (default: PIN_TESTDRIVE_TOKEN or discovery file)")
    parser.add_argument("--http-timeout", type=float, default=30.0)
    sub = parser.add_subparsers(dest="command", required=True)

    p = sub.add_parser("status", help="hub, shards, players and client agents")
    p.add_argument("--json", action="store_true")
    p.set_defaults(func=cmd_status)

    p = sub.add_parser("list", help="list scenarios")
    p.add_argument("patterns", nargs="*")
    p.add_argument("--tag", action="append")
    p.add_argument("--scenarios-from", action="append", help="extra scenario .py file or folder")
    p.set_defaults(func=cmd_list)

    p = sub.add_parser("run", help="run scenarios (attach to a running stack, or --launch one)")
    p.add_argument("patterns", nargs="*", help="scenario ids or globs (default: all except destructive/slow)")
    p.add_argument("--tag", action="append", help="only scenarios with this tag (repeatable)")
    p.add_argument("--all", action="store_true", help="include destructive and slow scenarios")
    p.add_argument("--scenarios-from", action="append", help="extra scenario .py file or folder")
    p.add_argument("--param", action="append", help="key=value or <scenario id>.key=value (JSON values accepted)")
    p.add_argument("--target", help="client agent selector (agent:<id>, ui:MainUI, char:<guid>); default: paired automatically")
    p.add_argument("--player", default="*", help="server character selector (guid, name:<name>); default: paired automatically")
    p.add_argument("--out", help="run directory (default Tools/testdrive/runs/<timestamp>)")
    p.add_argument("--connect-timeout", type=float, default=60.0)
    p.add_argument("--world-timeout", type=float, default=240.0, help="wait this long for the client to enter the world")
    p.add_argument("--fail-fast", action="store_true")
    p.add_argument("--coverage", action="store_true", help="also write coverage.md for this run")
    p.add_argument("--launch", action="store_true", help="start WebHostManager, MatrixServer, GameServer and the client")
    p.add_argument("--no-client", action="store_true", help="with --launch: start the servers only")
    p.add_argument("--client-background", action="store_true",
                   help="with --launch: request a nonactivating initial client window (Windows; not headless)")
    p.add_argument("--client-restarts", type=int, default=3,
                   help="with --launch: relaunch a crashed client this many times and go on (0 = block the rest)")
    p.add_argument("--client-hang-s", type=float, default=120,
                   help="with --launch: restart a client whose agent stays silent this long while in the world (0 = never)")
    p.add_argument("--client-min-fps", type=float, default=4.0,
                   help="restart the client when its title shows fewer fps three checks in a row (0 disables)")
    p.add_argument("--client-memory-mb", type=int, default=2200,
                   help="with --launch: restart the (32-bit) client at scenario/batch boundaries above this private memory (0 = never)")
    p.add_argument("--client-cpu-percent", type=float, default=80.0,
                   help="with --launch: restart the client after it exceeds this percentage of total machine CPU capacity (0 = never)")
    p.add_argument("--client-cpu-seconds", type=float, default=60.0,
                   help="with --launch: CPU must remain over the limit this long before restarting the client")
    p.add_argument("--keep", action="store_true", help="with --launch: leave the processes running")
    p.add_argument("--relay", action="store_true",
                   help="with --launch: route every client through multi-client UDP relays (26000/26001) for lag tests")
    p.add_argument("--config", default="auto", choices=("auto", "Release", "Debug"))
    p.add_argument("--port", type=int, default=4499)
    p.add_argument("--no-wiretap", action="store_true")
    p.add_argument("--firefall", help="Firefall install folder (default: PIN_FIREFALL_DIR or Steam libraries)")
    p.add_argument("--queue", default="Open World", help="client -queue argument (auto enters the world)")
    p.add_argument("--no-queue", action="store_true", help="do not pass -queue (stay at character selection)")
    p.add_argument("--client-arg", action="append", help="extra client argument (repeatable)")
    p.add_argument("--server-timeout", type=float, default=120.0)
    p.set_defaults(func=cmd_run)

    p = sub.add_parser("coverage", help="coverage report from run directories")
    p.add_argument("runs", nargs="+", help="run directories, or a folder of runs (e.g. Tools/testdrive/runs)")
    p.add_argument("--out", help="markdown output (default: <run>/coverage.md, or TESTDRIVE_COVERAGE.md for several runs)")
    p.add_argument("--root", help="repository root for the universes")
    p.add_argument("--client-gui", action="append", help="extracted client system/gui folder (full client API universe)")
    p.add_argument("--min", action="append", help="area=percent threshold, e.g. client.ops=80 (exit 1 below)")
    p.set_defaults(func=cmd_coverage)

    p = sub.add_parser("client", help="send one op to the client agent and print its value")
    p.add_argument("op")
    p.add_argument("args", nargs="?", help="JSON object of arguments")
    p.add_argument("--target", default="*")
    p.add_argument("--timeout", type=float, default=30.0)
    p.set_defaults(func=cmd_client)

    p = sub.add_parser("call", help="call a client Lua API function, e.g. call Player.GetPosition")
    p.add_argument("fn")
    p.add_argument("fn_args", nargs="*")
    p.add_argument("--target", default="*")
    p.add_argument("--timeout", type=float, default=30.0)
    p.set_defaults(func=cmd_call)

    p = sub.add_parser("snapshot", help="server snapshot (and --client snapshot) of a character")
    p.add_argument("--player", default="*")
    p.add_argument("--target", default="*")
    p.add_argument("--include", nargs="*")
    p.add_argument("--client", action="store_true")
    p.set_defaults(func=cmd_snapshot)

    p = sub.add_parser("admin", help="run admin fixtures as a character")
    p.add_argument("commands", nargs="+")
    p.add_argument("--player", default="*")
    p.set_defaults(func=cmd_admin)

    p = sub.add_parser("tail", help="follow the unified timeline")
    p.add_argument("--since", type=int)
    p.add_argument("--back", type=int, default=50, help="start this many entries back (default 50)")
    p.add_argument("--src", help="comma separated sources (client,server,wire,fixture,hub,mark)")
    p.add_argument("--kind", help="comma separated kind prefixes (event:,bus:,s2c:,c2s:...)")
    p.add_argument("--seconds", type=float, help="stop after this many seconds")
    p.add_argument("--json", action="store_true")
    p.add_argument("--width", type=int, default=160)
    p.set_defaults(func=cmd_tail)
    return parser


def main(argv: list[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
    try:
        return args.func(args)
    except HubError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 3


if __name__ == "__main__":
    sys.exit(main())

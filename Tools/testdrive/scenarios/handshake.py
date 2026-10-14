"""Hub <-> agent plumbing: the command path, wake-ups and clock alignment the other scenarios rely on."""
from __future__ import annotations

from ..scenario import scenario
from ..session import Tandem
from ..timeline import Match


@scenario("hub.status", "The hub answers and reports its own state", tags=("smoke",), requires="hub",
          covers=("testdrive.hub",), timeout=30)
def hub_status(td: Tandem) -> None:
    status = td.hub.status()
    td.check(status.get("service") == "pin-testdrive", "service identifies as pin-testdrive", str(status.get("service")))
    td.check(bool(status.get("version")), "hub reports a protocol version", str(status.get("version")))
    td.check(int(status.get("timeline_seq", 0)) >= 1, "timeline is recording", f"seq {status.get('timeline_seq')}")
    wire = status.get("wiretap") or {}
    td.note(f"wiretap enabled={wire.get('enabled')} detail={wire.get('detail')}", wiretap=wire)
    seq = td.mark("hub.status.probe", probe=True)
    entry = td.wait("mark:hub.status.probe", "mark", timeout=5, after=seq - 1, char=None)
    td.check(entry.seq == seq, "marks land in the timeline at the sequence the hub returned", f"{entry.seq} == {seq}")


@scenario("agent.handshake", "A client command makes the full round trip and lands in the timeline in causal order",
          tags=("smoke",), requires="agent", covers=("testdrive.agent",), timeout=60)
def agent_handshake(td: Tandem) -> None:
    info = td.client("info")
    td.require(isinstance(info, dict) and info.get("version"), "agent answers 'info'", str(info)[:200])
    td.note(f"agent {info.get('agent')} uiset={info.get('uiset')} pcall={info.get('has_pcall')} "
            f"loadstring={info.get('has_loadstring')} degraded={info.get('degraded')}", info=info)
    td.check(not info.get("degraded"), "agent uses long-polling (not degraded to short polling)", str(info.get("degraded")))

    nonce = f"pintd-{td.tail.last_seq}"
    cmd = td.client_run("ping", echo=nonce)
    td.require(cmd.get("success"), "ping succeeds", str(cmd.get("error")))
    value = cmd.get("value") or {}
    td.check(value.get("echo") == nonce, "ping echoes its argument", f"{value.get('echo')!r}")
    roundtrip = cmd.get("roundtrip_ms")
    td.check(roundtrip is not None and roundtrip < 2500, "round trip under 2.5 s (wake-up works)", f"{roundtrip} ms")

    queued = td.wait("cmd:queued", "hub", where={"id": cmd["id"]}, timeout=5, char=None)
    delivered = td.wait("cmd:delivered", "hub", where={"id": cmd["id"]}, timeout=5, char=None)
    result = td.wait("result:ping", "client", where={"id": cmd["id"]}, timeout=5, char=None)
    td.check_order("queued -> delivered -> client result", queued, delivered, result)
    td.check(result.get("success") is True, "timeline result is marked successful")

    agents = [a for a in td.hub.agents() if f"agent:{a.get('id')}" == td.client_target or td.client_target == "*"]
    if agents:
        offset = agents[0].get("clock_offset_ms")
        td.check(offset is not None, "hub estimated the client clock offset", f"{offset}")
        td.check(result.get("mono_est") is not None, "client results carry an estimated server time")


@scenario("agent.async", "Asynchronous client ops resolve later without blocking other commands",
          tags=("smoke",), requires="agent", covers=("testdrive.agent",), timeout=60)
def agent_async(td: Tandem) -> None:
    slow = td.hub.enqueue("sleep", {"seconds": 1.0}, td.client_target, timeout_ms=15_000)
    fast = td.client_run("ping", echo="while-sleeping")
    td.check(fast.get("success"), "a ping completes while a sleep is pending", str(fast.get("error")))
    done = td.hub.command(slow["id"], wait_ms=10_000)
    td.require(done.get("state") == "completed" and done.get("success"), "sleep completes", str(done.get("error")))
    client_ms = done.get("client_ms") or 0
    td.check(client_ms >= 800, "sleep lasted about one second on the client clock", f"{client_ms} ms")
    sleep_result = td.wait("result:sleep", "client", where={"id": slow["id"]}, timeout=5, char=None)
    ping_result = td.wait("result:ping", "client", where={"id": fast["id"]}, timeout=5, char=None)
    td.check_order("the ping result precedes the sleep result", ping_result, sleep_result)
    # The match helper must see both results; this guards the timeline mirror as well.
    td.check(len(td.tail.find(Match(kind="result:*", where={"agent": lambda a: bool(a)}))) >= 2, "results are attributed to an agent")

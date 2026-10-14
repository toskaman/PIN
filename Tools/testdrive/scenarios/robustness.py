"""The agent itself: precise errors, event filtering, Lua eval and surviving a UI reload."""
from __future__ import annotations

import time

from ..scenario import scenario
from ..session import Tandem


@scenario("agent.errors", "Client-side failures come back as precise errors, not timeouts",
          tags=("smoke",), requires="agent", covers=("testdrive.agent",), timeout=60)
def errors(td: Tandem) -> None:
    # System exists in every UI set (Player does not in LoginUI, where the error is "unknown namespace").
    cmd = td.client_run("call", fn="System.ThisFunctionDoesNotExist", timeout=10)
    td.check(cmd.get("success") is False, "unknown client function fails")
    td.check("unknown member" in (cmd.get("error") or ""), "error names the missing member", str(cmd.get("error")))

    cmd = td.client_run("call", fn="os.execute", args=["echo"], timeout=10)
    td.check(cmd.get("success") is False and "not allowed" in (cmd.get("error") or ""),
             "namespaces outside the allow-list are refused", str(cmd.get("error")))

    cmd = td.client_run("no_such_op", timeout=10)
    td.check(cmd.get("success") is False and "unknown op" in (cmd.get("error") or ""), "unknown op is reported",
             str(cmd.get("error")))

    calls = td.calls("System.ThisFunctionDoesNotExist", ("System.GetLocale", []))
    td.check(len(calls) == 2 and calls[0].get("ok") is False and calls[1].get("ok") is True,
             "one failing call in a batch does not lose the others", str(calls)[:300])


def _nudge_health(td: Tandem) -> None:
    """Causes vitals events without changing the end state (1 damage, 1 heal)."""
    td.admin("hurtme 1", "healme 1", check=False)


@scenario("agent.events", "Event subscription filters what the client forwards",
          tags=("smoke", "fixture"), requires="world", covers=("testdrive.agent", "client.events"), timeout=60)
def events(td: Tandem) -> None:
    try:
        td.client("subscribe", mode="only", events=["ON_CHAT_MESSAGE"])
        td.client("ping")  # one more sync: events captured before the filter are flushed before the mark
        before = td.mark("events:only")
        _nudge_health(td)
        td.sleep(1.5)
        leaked = td.find("event:*", "client", after=before, where=lambda e: e.kind != "event:ON_CHAT_MESSAGE")
        td.check(not leaked, "only subscribed events are forwarded", ", ".join(sorted({e.kind for e in leaked}))[:300])
    finally:
        td.hub.run("subscribe", {"mode": "all"}, td.client_target, timeout=10)
    td.client("ping")
    before = td.mark("events:all")
    _nudge_health(td)
    td.sleep(1.5)
    seen = td.find("event:*", "client", after=before)
    td.check(bool(seen), "events are forwarded again after mode=all", ", ".join(sorted({e.kind for e in seen}))[:300])


@scenario("agent.eval", "Lua eval works when the client sandbox has loadstring",
          tags=("smoke",), requires="agent", covers=("testdrive.agent",), timeout=30)
def eval_(td: Tandem) -> None:
    info = td.client("info")
    if not info.get("has_loadstring"):
        cmd = td.client_run("eval", code="return 1")
        td.check(cmd.get("success") is False and "loadstring" in (cmd.get("error") or ""),
                 "eval refuses cleanly without loadstring", str(cmd.get("error")))
        return
    value = td.client("eval", code="return 6 * 7, 'x'")
    td.check(value == [42, "x"] or value == {"1": 42, "2": "x"}, "eval returns every value", repr(value))


@scenario("agent.reload_ui", "The agent comes back after a UI reload with the same session id",
          tags=("slow",), requires="world", covers=("testdrive.agent",), timeout=180)
def reload_ui(td: Tandem) -> None:
    before_info = td.client("info")
    loaded_before = before_info.get("loaded_ms")
    td.require(loaded_before is not None, "agent reports when it was loaded", str(before_info)[:200])
    td.mark("reload:begin", loaded_ms=loaded_before)
    td.client("reload_ui")
    deadline = time.monotonic() + td.remaining(150)
    after_info = None
    while time.monotonic() < deadline:
        cmd = td.hub.run("info", {}, td.client_target, timeout=10)
        value = cmd.get("value") or {}
        if cmd.get("success") and value.get("loaded_ms") is not None and value.get("loaded_ms") != loaded_before:
            after_info = value
            break
        td.sleep(1)
    td.require(after_info is not None, "a freshly loaded agent answers for the same character", td.client_target)
    # The client may leave and re-enter the world on a reload: wait until it is playing again for later scenarios.
    from ..session import wait_world_session
    wait_world_session(td.hub, td.remaining(120), td.client_target, td.player)
    world = td.call1("Player.IsReady")
    td.check(world is True or world == 1, "client in world again after the reload", repr(world))

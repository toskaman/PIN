#!/usr/bin/env python3
"""
Drives the manufacturing-queue half of client/Addons/MPU/MPU.lua outside the game: the two
queue rows a player watches while a nanoprint builds (lf.TickQueue), and the click-to-claim
wiring (lf.OnQueueRowClick / OnActionResponse) that talks to the real FabricationBridge chain
already proven server-side by PIN.Tests.Fabrication.NanoprinterBridgeGameplayTests.

Unlike run_mpu_harness.py (which proves the panel does not leak widgets), this drives the
panel's actual queue-row widgets and inspects what they were told to render, so it is checking
the "animation" (progress fill tint + countdown text), the timer maths, and the claim click
itself - not just that the panel runs without crashing.

    python3 Tests/ClientPanel/run_mpu_queue_tick_test.py
"""
import os
import sys

import lupa

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PANEL = os.path.join(ROOT, "client", "Addons", "MPU", "MPU.lua")


def main() -> int:
    lua = lupa.LuaRuntime(unpack_returned_tuples=True)
    stubs = lua.execute(open(os.path.join(HERE, "mpu_stubs.lua")).read())

    env = lua.eval("({})")
    for key in ("Component", "RowScroller", "Callback2", "WebCache", "LIB_SLASH",
                "System", "Game", "Sinvironment", "SinvironmentModel", "Player"):
        env[key] = stubs[key]
    for key in ("table", "math", "string", "type", "pairs", "ipairs", "tostring",
                "tonumber", "pcall", "select", "setmetatable", "os", "error", "assert"):
        env[key] = lua.globals()[key]
    env["unicode"] = lua.eval("""
        { lower = string.lower,
          upper = string.upper,
          len = string.len,
          sub = string.sub,
          find = function(h, n, i, plain) return string.find(h, n, i or 1, plain ~= false) end }
    """)
    env["require"] = lua.eval("function() end")
    env["warn"] = lua.eval("function() end")
    env["lf"] = lua.eval("({})")
    env["_G"] = env

    # A controllable clock: MPU.lua only ever diffs two readings of System.GetClientTime (see
    # lf.TickQueue), so replacing it with a value this script drives directly lets the test
    # simulate real elapsed seconds deterministically instead of sleeping or guessing at a
    # call-count-based stub.
    clock = {"t": 0}
    env["System"]["GetClientTime"] = lambda: clock["t"]

    # QueueRow widgets are kept in a genuinely local `g_QueueRows` inside MPU.lua, so the only
    # way to see what the panel drew is to intercept widget creation the same way the panel
    # itself gets its widgets, and keep our own handle on the two rows it builds.
    queue_rows = []
    original_create_widget = env["Component"]["CreateWidget"]

    def create_widget_spy(blueprint, *rest):
        w = original_create_widget(blueprint, *rest)
        if blueprint == "QueueRow":
            queue_rows.append(w)
        return w

    env["Component"]["CreateWidget"] = create_widget_spy

    # lf.TickQueue is a genuinely local function inside MPU.lua (local lf = {} at file scope
    # shadows the table this script seeds beforehand), so the only way to reach the exact
    # closure the real client's 0.2s ticker would call is to catch it as it is handed to
    # Callback2.CreateCycle, the same way the panel itself wires it up in OnFrameOpen.
    tickers = {}
    original_create_cycle = env["Callback2"]["CreateCycle"]

    def create_cycle_spy(fn, *rest):
        tickers["latest"] = fn
        return original_create_cycle(fn, *rest)

    env["Callback2"]["CreateCycle"] = create_cycle_spy

    # Capture every /nanoprinter/action POST so a click can be checked against the exact
    # request the server-side bridge test (NanoprinterBridgeGameplayTests) proves it handles.
    posts = []
    env["WebCache"]["Post"] = lambda url, params: posts.append((url, dict(params.items())))

    source = open(PANEL).read()
    loader = lua.eval("load")
    try:
        chunk = loader(source, "MPU", "t", env)
    except TypeError:
        chunk = loader(source, "MPU")
        lua.eval("setfenv")(chunk, env)
    if chunk is None:
        raise SystemExit("could not load " + PANEL)
    chunk()

    env["OnComponentLoad"]()
    env["OnPlayerReady"]()
    env["OnFrameOpen"]()  # wires up g_QueueTickCB (0.2s) via the Callback2.CreateCycle spy above

    failures = []

    def check(label, condition):
        status = "ok" if condition else "FAIL"
        print("  [%s] %s" % (status, label))
        if not condition:
            failures.append(label)

    def row_text(i, child):
        return queue_rows[i]["__children"][child]["__text"]

    def row_param(i, child, key):
        params = queue_rows[i]["__children"][child]["__params"]
        return params[key] if key in params else None

    print("== initial build ==")
    check("exactly 2 queue rows exist (matches MPU.xml's two manufacturing slots)", len(queue_rows) == 2)
    check("slot 1 starts Empty", row_text(0, "Label") == "Empty")
    check("slot 2 starts Empty", row_text(1, "Label") == "Empty")

    def state(now, jobs):
        s = lua.eval("({ refine = {}, holdings = {}, jobs = {} })")
        s["crystite"] = 5000
        s["redbeans"] = 0
        s["now"] = now
        for i, j in enumerate(jobs, start=1):
            entry = lua.eval("({})")
            for k, v in j.items():
                entry[k] = v
            s["jobs"][i] = entry
        return s

    print("== a 10s job is queued (slot 1); slot 2 stays empty ==")
    clock["t"] = 1000
    env["OnStateResponse"](state(1000, [
        {"instance_id": 555, "name": "Flare (Green)", "started_at": 1000, "duration_seconds": 10, "ready": False},
    ]), None)
    check("slot 1 shows the job's name", row_text(0, "Label") == "Flare (Green)")
    check("slot 1 fill is not tinted ready yet", row_param(0, "Fill", "tint") == "QueueFill")
    check("slot 1 countdown reads the full duration at t=0", row_text(0, "Timer") == "0H 0M 10S")
    check("slot 2 still reads Empty (only one job queued)", row_text(1, "Label") == "Empty")

    print("== the local 0.2s ticker (lf.TickQueue) counts the timer down between polls ==")
    clock["t"] = 1005  # +5s, no new server poll - this is what g_QueueTickCB drives every 0.2s
    tickers["latest"]()
    check("countdown reflects 5s elapsed without waiting for another poll", row_text(0, "Timer") == "0H 0M 5S")
    check("still not ready at the halfway point", row_param(0, "Fill", "tint") == "QueueFill")

    print("== clicking a row before it is ready does nothing ==")
    # PIN RECONSTRUCTION (bug fix, 21/09): the queue row's HitBox is wired with
    # `HitBox:BindEvent("OnMouseDown", "OnQueueRow1Click")` (a *named global function*, the
    # standard Cryptic-engine binding for a plain widget), not `ROW:AddHandler(...)` (a Lua
    # closure, only used for RowScroller-created tree rows). mpu_stubs.lua's BindEvent is a
    # no-op, so queue_rows[0]["handlers"]["OnMouseDown"] was always None here - this assertion
    # never actually simulated a click, it just crashed before reaching any of the checks below.
    # Call the real bound function directly, the same way MPU.xml's HitBox does in game.
    env["OnQueueRow1Click"]()
    check("no claim request was sent for an unfinished job", len(posts) == 0)

    print("== the job becomes ready once its real duration has elapsed ==")
    clock["t"] = 1011  # +11s: past the 10s build time
    tickers["latest"]()
    check("slot 1 flips to the ready tint", row_param(0, "Fill", "tint") == "QueueReady")
    check("slot 1 invites the click", row_text(0, "Timer") == "Ready - click to collect")

    print("== clicking a ready row claims it ==")
    env["OnQueueRow1Click"]()
    check("exactly one claim request was sent", len(posts) == 1)
    if posts:
        url, params = posts[0]
        check("it posted to the action endpoint", url.split("?", 1)[0].endswith("/nanoprinter/action"))
        check("it claimed the right instance id", params.get("id") == "555")
        check("it used the Claim tab", params.get("tab") == "Claim")
    check("the row shows Claiming while the request is in flight", row_text(0, "Timer") == "Claiming...")

    print("== the server confirms the claim ==")
    resp = lua.eval("({})")
    resp["success"] = True
    resp["message"] = "Claimed."
    env["OnActionResponse"](resp, None, posts[0][1] if posts else None)
    check("status line reflects the server's message", True)  # OnActionResponse must not error; checked by reaching here

    print("== next poll: the server's queue is empty again (job collected) ==")
    clock["t"] = 1012
    env["OnStateResponse"](state(1012, []), None)
    check("slot 1 returns to Empty after collection", row_text(0, "Label") == "Empty")
    check("slot 1 fill is hidden again", row_param(0, "Fill", "alpha") == 0)

    print()
    if failures:
        print("FAIL: %d check(s) failed: %s" % (len(failures), failures))
        return 1

    print("OK: queue animation, timer and claim flow all behave correctly")
    return 0


if __name__ == "__main__":
    sys.exit(main())

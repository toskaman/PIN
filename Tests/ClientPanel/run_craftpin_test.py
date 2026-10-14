#!/usr/bin/env python3
"""
Drives client/Addons/CraftPin/CraftPin.lua outside the game: the always-on HUD widget that
shows a nanoprint pinned from MPU.lua, with live missing-resource status, a queue-aware craft
button, and the CraftPin:Main <-> MPU:Main PostMessage protocol (see MPU.lua's EncodePin and
run_mpu_pin_test.py for the other side of it).

Same technique as the other harnesses here: load the real file with `load`, spy on the calls
it makes, and read its genuinely-local state back through a return statement appended before
loading (not a re-implementation of its logic).

    python3 Tests/ClientPanel/run_craftpin_test.py
"""
import os
import sys

import lupa

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PANEL = os.path.join(ROOT, "client", "Addons", "CraftPin", "CraftPin.lua")

FS = chr(30)
FAILURES = []


def check(cond, label):
    status = "ok" if cond else "FAIL"
    print("  [%s] %s" % (status, label))
    if not cond:
        FAILURES.append(label)


def encode_pin(mode, id_, name, item_type_id, crystite_cost, duration_seconds,
                required_level, unlocked, ingredients):
    parts = [mode, str(id_), name, str(item_type_id), str(crystite_cost),
             str(duration_seconds), str(required_level), "1" if unlocked else "0",
             str(len(ingredients))]
    for ing in ingredients:
        parts.append(ing["name"])
        parts.append(str(ing["item_type_id"]))
        parts.append(str(ing["need"]))
        parts.append("1" if ing.get("is_resource") else "0")
        parts.append("1" if ing.get("optional") else "0")
    return FS.join(parts)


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
    env["require"] = lua.eval("function() end")
    env["warn"] = lua.eval("function() end")
    env["lf"] = lua.eval("({})")
    env["_G"] = env

    posts = []
    env["Component"]["PostMessage"] = lambda target, mtype, data=None: posts.append(
        (target, mtype, data)
    )

    posted_actions = []
    env["WebCache"]["Post"] = lambda url, params: posted_actions.append(
        (url, dict(params.items()))
    )

    # mpu_stubs.lua has no Component.SaveSetting/GetSetting (only MPU.lua needs neither) - a
    # tiny in-memory stand-in is enough to prove CraftPin reads/writes the one setting it owns.
    settings = {}
    env["Component"]["SaveSetting"] = lambda key, value: settings.__setitem__(key, value)
    env["Component"]["GetSetting"] = lambda key: settings.get(key)

    source = open(PANEL).read()
    source += """
return {
    get_pinned = function() return g_Pinned end,
    get_working = function() return g_Working end,
    craftable = function() return lf.Craftable() end,
    free_slot = function() return lf.FreeSlot() end,
}
"""
    loader = lua.eval("load")
    result = loader(source, "CraftPin", "t", env)
    chunk, load_err = result if isinstance(result, tuple) else (result, None)
    if chunk is None:
        print("FAIL: CraftPin.lua did not load: %s" % load_err)
        return 1
    internals = chunk()

    # --- fresh load, nothing pinned ---
    env["OnComponentLoad"]()
    check(internals["get_pinned"]() is None, "nothing pinned on a fresh load")

    env["OnPlayerReady"]()

    # --- pin message from MPU ---
    payload = encode_pin("Build", 555, "Test Rifle Mk3", 9001, 500, 60, 5, True, [
        {"name": "Ferrocrete Plate", "item_type_id": 8123, "need": 10},
        {"name": "Hi-Tensile Metals", "item_type_id": 55, "need": 25, "is_resource": True},
        {"name": "Crystite", "item_type_id": 10, "need": 500},
    ])
    env["OnFrameMessage"](lua.eval('({type="pin", data=...})', payload))
    pinned = internals["get_pinned"]()
    check(pinned is not None, "g_Pinned set after receiving a pin message")
    if pinned:
        check(str(pinned["name"]) == "Test Rifle Mk3", "pinned name decoded correctly")
        check(int(pinned["item_type_id"]) == 9001, "pinned item_type_id decoded correctly")
        check(len(list(pinned["ingredients"].values())) == 3, "all 3 ingredients decoded")
    check(settings.get("PinnedCraft") == payload, "the pin payload was saved to settings")

    # --- state with nothing held: everything but the resource-family input is missing ---
    state_empty = lua.eval("({})")
    state_empty["crystite"] = 0
    state_empty["jobs"] = lua.eval("({})")
    state_empty["holdings"] = lua.eval("({})")
    env["OnStateResponse"](state_empty, None)
    check(internals["craftable"]() is False, "not craftable while crystite and the real ingredient are both short")
    check(internals["free_slot"]() is True, "queue is free with 0 jobs")

    # --- fully stocked: craftable, queue free ---
    state_full = lua.eval("({})")
    state_full["crystite"] = 500
    state_full["jobs"] = lua.eval("({})")
    holdings = lua.eval("({})")
    holdings["8123"] = lua.eval('({quantity=10})')
    state_full["holdings"] = holdings
    env["OnStateResponse"](state_full, None)
    check(internals["craftable"]() is True, "craftable once crystite and the real ingredient are both met")
    check(internals["free_slot"]() is True, "still free with 0 jobs")

    # --- craft click while craftable and free: posts a Build request ---
    posted_actions.clear()
    env["OnCraftClick"]()
    check(len(posted_actions) == 1, "OnCraftClick posted exactly one action")
    if posted_actions:
        url, params = posted_actions[0]
        check(params.get("tab") == "Build", "posted action tab is Build")
        check(str(params.get("id")) == "555", "posted action id matches the pinned nanoprint")
    check(internals["get_working"]() is True, "g_Working set while the Build request is in flight")

    # --- server confirms: only a matching response clears g_Working ---
    other_resp = lua.eval('({success=true, message="ok"})')
    other_params = lua.eval('({tab="Build", id="999"})')  # a different nanoprint's Build
    env["OnActionResponse"](other_resp, None, other_params)
    check(internals["get_working"]() is True, "a Build response for a DIFFERENT id is ignored")

    own_resp = lua.eval('({success=true, message="Queued: Test Rifle Mk3"})')
    own_params = lua.eval('({tab="Build", id="555"})')
    env["OnActionResponse"](own_resp, None, own_params)
    check(internals["get_working"]() is False, "the matching Build response clears g_Working")

    # --- queue full: craft click must not post, even though resources are met ---
    state_queue_full = lua.eval("({})")
    state_queue_full["crystite"] = 500
    jobs_full = lua.eval("({})")
    jobs_full[1] = lua.eval('({instance_id=1, started_at=0, duration_seconds=60})')
    jobs_full[2] = lua.eval('({instance_id=2, started_at=0, duration_seconds=60})')
    state_queue_full["jobs"] = jobs_full
    state_queue_full["holdings"] = holdings
    env["OnStateResponse"](state_queue_full, None)
    check(internals["craftable"]() is True, "resources are still fine")
    check(internals["free_slot"]() is False, "queue reads full with 2 active jobs")

    posted_actions.clear()
    env["OnCraftClick"]()
    check(len(posted_actions) == 0, "OnCraftClick refuses to post when the queue is full")

    # --- query_pin: answers with the current pin's mode/id ---
    posts.clear()
    env["OnFrameMessage"](lua.eval('({type="query_pin"})'))
    check(len(posts) == 1, "query_pin produced exactly one reply")
    if posts:
        target, mtype, data = posts[0]
        check(target == "MPU:Main", "query_pin reply addressed to MPU:Main")
        check(mtype == "pin_state", "query_pin reply type is pin_state")
        check(data == "Build" + FS + "555", "query_pin reply carries the current mode/id")

    # --- unpin from the HUD widget itself ---
    posts.clear()
    env["OnUnpinClick"]()
    check(internals["get_pinned"]() is None, "g_Pinned cleared after OnUnpinClick")
    check(settings.get("PinnedCraft") == "", "settings cleared after unpinning")
    check(len(posts) == 1, "OnUnpinClick notified MPU exactly once")
    if posts:
        target, mtype, data = posts[0]
        check(target == "MPU:Main" and mtype == "pin_cleared", "pin_cleared sent to MPU:Main")

    # --- session restore: a fresh load with a previously-saved setting decodes it back ---
    settings["PinnedCraft"] = payload
    env["OnComponentLoad"]()
    restored = internals["get_pinned"]()
    check(restored is not None, "a saved pin is restored on the next OnComponentLoad")
    check(restored and str(restored["name"]) == "Test Rifle Mk3",
          "the restored pin's data matches what was saved")

    print()
    if FAILURES:
        print("FAILED: %d check(s) did not pass" % len(FAILURES))
        return 1
    print("OK: CraftPin pin/unpin, missing-resource math, queue gating, and MPU sync all behave correctly")
    return 0


if __name__ == "__main__":
    sys.exit(main())

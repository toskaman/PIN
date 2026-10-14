#!/usr/bin/env python3
"""
Drives the pin-to-HUD half of client/Addons/MPU/MPU.lua outside the game: the PIN/PINNED
button next to the printed item's name plate, and the CraftPin:Main PostMessage protocol it
speaks to the separate CraftPin addon (client/Addons/CraftPin).

Like run_mpu_queue_tick_test.py, this drives the panel's real code (loaded with `load`, not
re-implemented here) and inspects what it actually did, not just that it ran without error.

    python3 Tests/ClientPanel/run_mpu_pin_test.py
"""
import os
import sys

import lupa

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PANEL = os.path.join(ROOT, "client", "Addons", "MPU", "MPU.lua")

FS = chr(30)

FAILURES = []


def check(cond, label):
    status = "ok" if cond else "FAIL"
    print("  [%s] %s" % (status, label))
    if not cond:
        FAILURES.append(label)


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

    # Capture every Component.PostMessage the panel sends, the same spying technique the
    # other harnesses use for WebCache.Post/Component.CreateWidget.
    posts = []
    env["Component"]["PostMessage"] = lambda target, mtype, data=None: posts.append(
        (target, mtype, data)
    )

    source = open(PANEL).read()
    # "Piège du client" (nanoprinter-etat.md): g_Selected/g_PinnedKey are genuinely local to
    # the chunk, so the only way to read them from outside is a source-level return appended
    # before loading it, same technique already used elsewhere in this project's harnesses to
    # reach g_Owned/W.
    source += """
return {
    get_selected = function() return g_Selected end,
    get_pinned_key = function() return g_PinnedKey end,
    encode_pin = EncodePin,
}
"""
    loader = lua.eval("load")
    result = loader(source, "MPU", "t", env)
    if isinstance(result, tuple):
        chunk, load_err = result
    else:
        chunk, load_err = result, None
    if chunk is None:
        print("FAIL: MPU.lua did not load: %s" % load_err)
        return 1
    internals = chunk()

    env["OnComponentLoad"]()
    env["OnPlayerReady"]()

    catalog = lua.eval("({ build = {}, research = {} })")
    build_list = catalog["build"]
    def add_build(idx, id_, name, item_type_id, crystite_cost, ings):
        entry = lua.eval("({})")
        entry["id"] = id_
        entry["name"] = name
        entry["category"] = "Weapons"
        entry["item_type_id"] = item_type_id
        entry["craftable"] = True  # unlocked, per the server's own field name
        entry["stage"] = 1
        entry["crystite_cost"] = crystite_cost
        entry["duration_seconds"] = 60
        entry["required_level"] = 5
        ing_list = lua.eval("({})")
        for j, ing in enumerate(ings, start=1):
            e = lua.eval("({})")
            for k, v in ing.items():
                e[k] = v
            ing_list[j] = e
        entry["ingredients"] = ing_list
        build_list[idx] = entry

    # Entry 1: a Build-mode nanoprint with one real ingredient (short) and one resource-family
    # ingredient, so the pin payload round-trip covers both is_resource states.
    add_build(1, "555", "Test Rifle Mk3", 9001, 500, [
        {"name": "Ferrocrete Plate", "item_type_id": 8123, "is_resource": False,
         "need": 10, "optional": False},
        {"name": "Hi-Tensile Metals", "item_type_id": 55, "is_resource": True,
         "need": 25, "optional": False},
        {"name": "Crystite", "item_type_id": 10, "is_resource": False,
         "need": 500, "optional": False},
    ])
    catalog["research"] = lua.eval("({})")

    state = lua.eval("({})")
    state["now"] = 1000
    state["crystite"] = 0        # short on crystite: not affordable, but that must not affect pin
    state["redbeans"] = 0
    state["jobs"] = lua.eval("({})")
    state["refine"] = lua.eval("({})")
    state["holdings"] = lua.eval("({})")

    env["OnCatalogResponse"](catalog, None)
    env["OnStateResponse"](state, None)

    selected = internals["get_selected"]()
    check(selected is not None, "a nanoprint auto-selected itself after catalog+state arrived")
    check(selected and str(selected["__mode"]) == "Build", "the auto-selection is Build-mode")

    # --- pin ---
    posts.clear()
    env["OnPinClick"]()
    check(len(posts) == 1, "OnPinClick sent exactly one PostMessage")
    if posts:
        target, mtype, data = posts[0]
        check(target == "CraftPin:Main", "pin message addressed to CraftPin:Main")
        check(mtype == "pin", "message type is 'pin'")
        fields = data.split(FS) if data else []
        check(len(fields) >= 9, "pin payload has the 9 header fields")
        if len(fields) >= 9:
            check(fields[0] == "Build", "payload mode field is Build")
            check(fields[1] == "555", "payload id field matches the selected entry")
            check(fields[2] == "Test Rifle Mk3", "payload name field matches")
            check(fields[3] == "9001", "payload item_type_id field matches")
            check(fields[7] == "1", "payload unlocked flag is set (server's craftable=true)")
            check(fields[8] == "3", "payload ingredient count is 3")
        # decode round-trip via the exact same EncodePin the panel used
        check(data == internals["encode_pin"](selected),
              "EncodePin is deterministic for the same entry")

    check(internals["get_pinned_key"]() == "Build:555", "g_PinnedKey set after pinning")

    # (The button's own text/tint are read from W.PinButton/W.PinText, which stay genuinely
    # local to the chunk like g_Selected/g_PinnedKey; g_PinnedKey is what lf.UpdatePinButton
    # derives that label from, so checking it here is checking the same source of truth.)

    # --- unpin (second click toggles) ---
    posts.clear()
    env["OnPinClick"]()
    check(len(posts) == 1, "second click sent exactly one PostMessage")
    if posts:
        target, mtype, data = posts[0]
        check(target == "CraftPin:Main", "unpin message addressed to CraftPin:Main")
        check(mtype == "unpin", "message type is 'unpin'")
    check(internals["get_pinned_key"]() is None, "g_PinnedKey cleared after unpinning")

    # --- pin_state echo from CraftPin (e.g. restored from a previous session) ---
    posts.clear()
    env["OnFrameMessage"](lua.eval('({type="pin_state", data="Build' + FS + '555"})'))
    check(internals["get_pinned_key"]() == "Build:555",
          "pin_state message from CraftPin updates g_PinnedKey")

    # --- pin_cleared echo (player unpinned from the HUD widget itself) ---
    env["OnFrameMessage"](lua.eval('({type="pin_cleared", data="Build' + FS + '555"})'))
    check(internals["get_pinned_key"]() is None,
          "pin_cleared message for the currently-pinned entry clears g_PinnedKey")

    # A pin_cleared for a DIFFERENT entry than what's currently pinned must be ignored (guards
    # against a stale echo racing a newer pin).
    env["OnFrameMessage"](lua.eval('({type="pin_state", data="Build' + FS + '555"})'))
    env["OnFrameMessage"](lua.eval('({type="pin_cleared", data="Build' + FS + '999"})'))
    check(internals["get_pinned_key"]() == "Build:555",
          "pin_cleared for a stale/different id does not clear the current pin")

    print()
    if FAILURES:
        print("FAILED: %d check(s) did not pass" % len(FAILURES))
        return 1
    print("OK: pin-to-HUD button, message protocol, and pin_state/pin_cleared sync all behave correctly")
    return 0


if __name__ == "__main__":
    sys.exit(main())

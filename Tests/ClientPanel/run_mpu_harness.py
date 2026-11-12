#!/usr/bin/env python3
"""
Drives client/Addons/MPU/MPU.lua outside the game to prove the panel stays bounded.

The client's RowScroller hands a row's widget back on Reset() without destroying it, so a
panel that creates a widget per row per render grows the client's memory until it falls over.
This feeds the panel a catalogue the size of the real one, renders it many times the way a
session would, and checks that the number of live widgets stops growing.

    python3 Tests/ClientPanel/run_mpu_harness.py
"""
import os
import sys

import lupa

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PANEL = os.path.join(ROOT, "client", "Addons", "MPU", "MPU.lua")

BUILD_ENTRIES = 1348
POLLS = 60
HARNESS_CHARACTER_ID = "1234567890123456"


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

    source = open(PANEL).read()

    # A check that never fails is worth nothing: MPU_NOPOOL=1 puts back the behaviour the
    # pool replaced - a fresh widget for every row of every render - and the run must fail.
    if os.environ.get("MPU_NOPOOL"):
        source = source.replace(
            "\tlocal WIDGET = g_RowPool[g_RowPoolUsed]",
            "\tlocal WIDGET = nil")

    # Lua 5.4+ takes the environment as load()'s fourth argument; 5.1 needs setfenv.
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

    subscriptions = stubs["subscriptions"]
    subscription_urls = [str(subscriptions[i]["url"]) for i in range(1, len(subscriptions) + 1)]
    expected_routes = ("/nanoprinter/state", "/nanoprinter/catalog", "/nanoprinter/action")
    if len(subscription_urls) != len(expected_routes) or any(
        not any(route in url and "cid=" + HARNESS_CHARACTER_ID in url for url in subscription_urls)
        for route in expected_routes
    ):
        raise SystemExit("MPU subscriptions must route all three requests to the active character")

    catalog = lua.eval("({ build = {}, research = {} })")
    categories = ["Frames", "Weapons", "Abilities", "Equipment", "Consumables", "Resources"]
    for i in range(1, BUILD_ENTRIES + 1):
        entry = lua.eval("({})")
        entry["id"] = str(i)
        entry["name"] = "Print %04d" % i
        entry["category"] = categories[i % len(categories)]
        entry["item_type_id"] = 1000 + i
        entry["craftable"] = True
        entry["stage"] = (i % 4) + 1
        entry["crystite_cost"] = 100
        ingredients = lua.eval("({})")
        for k in range(1, 4):
            ing = lua.eval("({})")
            ing["name"] = "Res %d" % k
            ing["item_type_id"] = 90000 + k
            ing["need"] = 10
            ingredients[k] = ing
        entry["ingredients"] = ingredients
        catalog["build"][i] = entry

    def make_state(crystite):
        state = lua.eval("({ refine = {}, holdings = {}, jobs = {} })")
        state["crystite"] = crystite
        state["redbeans"] = 0
        for k in range(1, 4):
            state["holdings"][str(90000 + k)] = lua.eval("({ quantity = 10, quality = 1 })")
        state["jobs"][1] = lua.eval(
            "({ instance_id = 777, started_at = 0, duration_seconds = 1, ready = true, name = 'Harness job' })"
        )
        return state

    env["OnCatalogResponse"](catalog, None)

    marks = []
    for poll in range(POLLS):
        env["OnStateResponse"](make_state(1000 + poll), None)
        if poll == 0:
            env["OnQueueRow1Click"]()
        # Open every category, the worst case a player can produce, by clicking the rows
        # the way the game does: through the handler the RowScroller binds on each row.
        if poll == 2:
            for _ in range(len(categories) + 2):
                clicked = False
                rows = stubs["scroller"]["rows"]
                for i in range(1, len(rows) + 1):
                    row = rows[i]
                    label = row["WIDGET"]["__children"]["Label"]
                    text = label["__text"] if label is not None else ""
                    if isinstance(text, str) and text.startswith("+ "):
                        row["handlers"]["OnMouseDown"]()
                        clicked = True
                        break
                if not clicked:
                    break
        # A real session redraws the tree constantly: every selection and every category
        # toggle rebuilds it. That is the path a per-render widget would leak on.
        rows = stubs["scroller"]["rows"]
        if len(rows) > 3:
            index = 3 + (poll * 7) % max(len(rows) - 3, 1)
            handler = rows[index]["handlers"]["OnMouseDown"]
            if handler is not None:
                handler()
        if poll % 9 == 0:
            for i in range(1, len(rows) + 1):
                label = rows[i]["WIDGET"]["__children"]["Label"]
                text = label["__text"] if label is not None else ""
                if isinstance(text, str) and (text.startswith("- ") or text.startswith("+ ")):
                    rows[i]["handlers"]["OnMouseDown"]()
                    break

        if poll == 0:
            env["OnBuildClick"]()

        if poll in (10, 25, 40):
            marks.append(stubs["live"])

    final = stubs["live"]
    marks.append(final)

    rows = len(stubs["scroller"]["rows"])
    print("catalogue: %d prints, %d polls, every category expanded" % (BUILD_ENTRIES, POLLS))
    print("rows drawn: %d" % rows)
    print("widgets created: %d, destroyed: %d, live: %d" % (stubs["created"], stubs["removed"], final))
    print("live at polls 10/25/40/end: %s" % (marks,))

    failures = []

    # The property that matters: a session does not grow. Without the row pool this climbs
    # by roughly the number of visible rows on every redraw and never comes back down.
    # A few widgets either way is just a different entry selected, with a different number
    # of ingredient plates on screen. A leak is thousands.
    growth = marks[-1] - marks[0]
    if growth > 64:
        failures.append("live widget count grew by %d between poll 10 and the end" % growth)

    # Each TreeRow is itself plus a Label, a Sel and an Accent bar (the modernisation
    # pass's hover/selection accent strip), so the render budget caps the tree at about
    # four widgets per row; the rest is the panel's own chrome.
    ceiling = 4 * (rows + 32) + 200
    if final > ceiling:
        failures.append("%d live widgets, above the %d the render budget allows" % (final, ceiling))

    posts = stubs["posts"]
    posted_actions = [posts[i] for i in range(1, len(posts) + 1)]
    posted_tabs = {str(action["body"]["tab"]) for action in posted_actions}
    if not {"Build", "Claim"}.issubset(posted_tabs):
        failures.append("harness did not exercise both build and claim actions")
    if any(str(action["body"]["cid"]) != HARNESS_CHARACTER_ID for action in posted_actions):
        failures.append("MPU action POST omitted or changed the active character id")

    if failures:
        for f in failures:
            print("FAIL: " + f)
        return 1

    print("OK: bounded and flat")
    return 0


if __name__ == "__main__":
    sys.exit(main())

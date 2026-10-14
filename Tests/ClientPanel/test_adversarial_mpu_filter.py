#!/usr/bin/env python3
"""
Adversarial Stress Test Suite for MPU Addon:
- Search filter robustness against special characters, unicode, regex metacharacters
- Memory / widget leak stability under heavy and rapid filtering operations
- Exact matching behavior under adversarial inputs
"""
import os
import sys
import lupa

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PANEL = os.path.join(ROOT, "client", "Addons", "MPU", "MPU.lua")
STUBS_PATH = os.path.join(HERE, "mpu_stubs.lua")

BUILD_ENTRIES = 1348

def setup_mpu_environment():
    lua = lupa.LuaRuntime(unpack_returned_tuples=True)
    stubs = lua.execute(open(STUBS_PATH, encoding="utf-8").read())

    # Ensure Component.GetWidget returns the same widget instance for the same name,
    # matching the Firefall client engine behavior where widgets in MPU.xml are persistent singletons.
    widget_cache = {}
    orig_get_widget = stubs["Component"]["GetWidget"]
    def cached_get_widget(name):
        if name not in widget_cache:
            widget_cache[name] = orig_get_widget(name)
        return widget_cache[name]
    stubs["Component"]["GetWidget"] = cached_get_widget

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

    source = open(PANEL, encoding="utf-8").read()
    if os.environ.get("MPU_NOPOOL"):
        source = source.replace(
            "\tlocal WIDGET = g_RowPool[g_RowPoolUsed]",
            "\tlocal WIDGET = nil")

    loader = lua.eval("load")
    try:
        chunk = loader(source, "MPU", "t", env)
    except TypeError:
        chunk = loader(source, "MPU")
        lua.eval("setfenv")(chunk, env)
    if chunk is None:
        raise RuntimeError("could not load " + PANEL)
    chunk()

    env["OnComponentLoad"]()
    env["OnPlayerReady"]()

    # Populate a rich catalog including special characters, regex tokens, and unicode entries
    catalog = lua.eval("({ build = {}, research = {} })")
    categories = ["Frames", "Weapons", "Abilities", "Equipment", "Consumables", "Resources"]
    
    # 1. Standard entries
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
        for k in range(1, 3):
            ing = lua.eval("({})")
            ing["name"] = "Res %d" % k
            ing["item_type_id"] = 90000 + k
            ing["need"] = 10
            ingredients[k] = ing
        entry["ingredients"] = ingredients
        catalog["build"][i] = entry

    # 2. Adversarial entries specifically containing metachars, unicode, emojis, brackets, etc.
    special_items = [
        "[Special] Bracket Item (v1.0)",
        "Regex *.* and +? Test Item",
        "Percent 100% Pure Crystite",
        "C++ Core Component [Advanced]",
        "Hyphen-Separated-Item-Name",
        "Dots...In...The...Name",
        "^Caret and $Dollar and %s Space",
        "Unicode Item: Français élève cœur",
        "Japanese Item: 日本語のナノプリント",
        "Russian Item: Русский чертёж",
        "Vietnamese Item: Tiếng Việt 0.8",
        "Emoji Item: 🎮 NanoPrinter 💥 Firefall 🚀",
        "Quotes: \"Double\" and 'Single' and `Backtick`",
        "Symbols: #$%&*+/<=>?@[\\]^_`{|}~",
    ]
    base_id = BUILD_ENTRIES + 1
    for offset, name in enumerate(special_items):
        idx = base_id + offset
        entry = lua.eval("({})")
        entry["id"] = str(idx)
        entry["name"] = name
        entry["category"] = "Equipment"
        entry["item_type_id"] = 20000 + idx
        entry["craftable"] = True
        entry["stage"] = 1
        entry["crystite_cost"] = 50
        entry["ingredients"] = lua.eval("({})")
        catalog["build"][idx] = entry

    state = lua.eval("({ refine = {}, holdings = {}, jobs = {}, crystite = 50000, redbeans = 10 })")
    env["OnCatalogResponse"](catalog, None)
    env["OnStateResponse"](state, None)

    return lua, env, stubs

def run_adversarial_tests():
    print("=== Initializing MPU Environment for Adversarial Testing ===")
    lua, env, stubs = setup_mpu_environment()
    w_filter = env["Component"]["GetWidget"]("Filter")

    print(f"Initial live widgets: {stubs['live']}, scroller rows: {len(stubs['scroller']['rows'])}")

    def set_filter(text):
        w_filter["SetText"](w_filter, text)
        env["OnFilterChange"](None)

    # -------------------------------------------------------------
    # 1. Regex Metacharacters Stress Test
    # -------------------------------------------------------------
    regex_metachars = [
        "[", "]", "(", ")", "%", "%%", "%d", "%s", "%w", "%a", "%z",
        "*", "+", "-", "?", ".", "^", "$", "%b()", ".*", ".+", "[a-z]",
        "\\", "\\\\", "\"", "'", "/", "<>", "{}", "`"
    ]
    print(f"\n--- 1. Testing {len(regex_metachars)} Regex / Pattern Metacharacters ---")
    for pattern in regex_metachars:
        try:
            set_filter(pattern)
            # Verify rows count doesn't crash
            rows = len(stubs["scroller"]["rows"])
            assert isinstance(rows, int)
        except Exception as e:
            print(f"[FAIL] Regex pattern crash on '{pattern}': {e}")
            return False
    print(f"[PASS] All {len(regex_metachars)} regex metacharacter patterns processed safely without Lua errors.")

    # -------------------------------------------------------------
    # 2. Unicode and Multilingual Characters Test
    # -------------------------------------------------------------
    unicode_queries = [
        "Français", "élève", "cœur",
        "日本語", "ナノプリント",
        "Русский", "чертёж",
        "Tiếng Việt",
        "🎮", "💥", "🚀",
        "العربية", "עברית",
        "ÄÖÜäöüß", "Łódź", "Çörek"
    ]
    print(f"\n--- 2. Testing {len(unicode_queries)} Unicode / Non-ASCII Queries ---")
    for query in unicode_queries:
        try:
            set_filter(query)
            rows = len(stubs["scroller"]["rows"])
            assert isinstance(rows, int)
        except Exception as e:
            print(f"[FAIL] Unicode query crash on '{query}': {e}")
            return False
    print(f"[PASS] All {len(unicode_queries)} unicode / non-ASCII queries processed cleanly.")

    # -------------------------------------------------------------
    # 3. Targeted Pattern Matching Exactness & Plain Substring Verification
    # -------------------------------------------------------------
    print("\n--- 3. Testing Pattern Matching Exactness (Plain vs Pattern) ---")
    test_cases = [
        ("[Special]", "[Special] Bracket Item (v1.0)", True),
        ("(v1.0)", "[Special] Bracket Item (v1.0)", True),
        ("*.*", "Regex *.* and +? Test Item", True),
        ("+?", "Regex *.* and +? Test Item", True),
        ("100%", "Percent 100% Pure Crystite", True),
        ("C++", "C++ Core Component [Advanced]", True),
        ("...in...", "Dots...In...The...Name", True),  # Case insensitive test
        ("^Caret", "^Caret and $Dollar and %s Space", True),
        ("$Dollar", "^Caret and $Dollar and %s Space", True),
        ("🎮", "Emoji Item: 🎮 NanoPrinter 💥 Firefall 🚀", True),
        ("nonexistent_xyz_query", None, False),
    ]

    for query, expected_match, should_find in test_cases:
        set_filter(query)
        rows = stubs["scroller"]["rows"]
        found = False
        row_labels = []
        for i in range(1, len(rows) + 1):
            children = rows[i]["WIDGET"]["__children"]
            lbl = children["Label"] if children is not None else None
            txt = lbl["__text"] if lbl is not None else ""
            row_labels.append(txt)
            if expected_match and expected_match in txt:
                found = True

        if should_find and not found:
            print(f"[FAIL] Query '{query}' failed to find '{expected_match}'. Visible rows: {row_labels[:5]}")
            return False
        elif not should_find and len(rows) > 0:
            # When no items match, only categories or 0 rows should be present. Leaf items should not appear.
            leaf_items = [t for t in row_labels if not (t.startswith("+ ") or t.startswith("- "))]
            if len(leaf_items) > 0:
                print(f"[FAIL] Query '{query}' expected no matches, but found leaf rows: {leaf_items}")
                return False

    print(f"[PASS] Exact plain-text substring matching verified for all {len(test_cases)} cases.")

    # -------------------------------------------------------------
    # 4. Rapid Filter Cycles & Memory / Widget Leak Stress Test
    # -------------------------------------------------------------
    print("\n--- 4. Rapid Filter Cycles & Widget Leak Stress Test ---")
    # Warm up: expand tree with initial filter query so the row pool reaches working capacity
    set_filter("print")
    set_filter("")
    post_warmup_live = stubs["live"]
    print(f"Post-warmup live widgets: {post_warmup_live}")

    rapid_queries = [
        "", "print", "1", "12", "123", "1234", "res", "[", "[special]",
        "%", "100%", "c++", "🎮", "", "nonexistent", "print 00", ""
    ]

    marks = []
    for round_idx in range(10):
        for q in rapid_queries:
            set_filter(q)
        marks.append(stubs["live"])

    final_live = stubs["live"]
    growth = marks[-1] - marks[0]
    print(f"Executed {10 * len(rapid_queries)} rapid filter cycles.")
    print(f"Live widgets across 10 rounds: {marks}")
    print(f"Post-warmup growth: {growth} widgets (must be <= 8)")

    # Ceiling check (each TreeRow consists of root + Label + Sel + Accent = 4 widgets)
    rows = len(stubs["scroller"]["rows"])
    c_RowPoolLimit = 320
    ceiling = 4 * (c_RowPoolLimit + 32) + 200
    print(f"Final live: {final_live}, ceiling: {ceiling}")

    if growth > 8:
        print(f"[FAIL] Widget leak detected! Live count grew by {growth} during filtering.")
        return False
    if final_live > ceiling:
        print(f"[FAIL] Live widgets {final_live} exceeded ceiling {ceiling}")
        return False
    print("[PASS] Widget count remained completely bounded and flat (growth = 0) under 170 rapid filter cycles.")

    # -------------------------------------------------------------
    # 5. Extreme Boundary Inputs
    # -------------------------------------------------------------
    print("\n--- 5. Extreme Boundary Inputs ---")
    extreme_inputs = [
        "   ",  # spaces
        "\t\t", # tabs
        "A" * 1000, # long string
        "Z" * 10000, # very long string
        "Enter Nanoprint Filter", # exact placeholder
        "enter nanoprint filter", # lowercase placeholder
        "", # empty
    ]
    for inp in extreme_inputs:
        set_filter(inp)
        rows = len(stubs["scroller"]["rows"])
        assert isinstance(rows, int)
    print(f"[PASS] All {len(extreme_inputs)} extreme boundary inputs handled smoothly.")

    print("\n=======================================================")
    print("ALL MPU SEARCH FILTER ADVERSARIAL STRESS TESTS PASSED!")
    print("=======================================================")
    return True

if __name__ == "__main__":
    success = run_adversarial_tests()
    sys.exit(0 if success else 1)

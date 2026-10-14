"""Execute the shipped OnDisplayLogin against native-like Cvar validation (Lua 5.1)."""
from pathlib import Path

import pytest

SOURCE = Path(__file__).resolve().parents[2] / "client_patch/Firefall_Game_Files/system/gui/components/LoginUI/AccountLogin/AccountLogin.lua"
ARGUMENTS = ("account", "pass", "char", "host", "server", "zone", "queue", "posX", "posY", "posZ", "aimX", "aimY")


@pytest.mark.parametrize("supplied", [
    {"account": "ReleaseTest", "pass": "test", "host": "127.0.0.1", "queue": "Open World"},
    {"account": "ReleaseTest", "pass": "test"},
    {key: "0" for key in ARGUMENTS},
])
def test_quick_login_copies_only_present_arguments_and_continues(supplied):
    lua = pytest.importorskip("lupa.lua51").LuaRuntime(unpack_returned_tuples=True)
    lua.globals().arguments = lua.table_from(supplied)
    lua.execute("""
        cvars = {}; writes = {}; loginCalls = 0
        System = {
            GetLastError = function() return nil end,
            GetArg = function(key) return arguments[key] end,
            GetCvar = function(key) return cvars[key] end,
            SetCvar = function(key, value, persistent)
                assert(value ~= nil, 'Bad value supplied: '..key)
                assert(persistent == true)
                cvars[key] = value; writes[key] = value
            end
        }
        local widget = {
            ParamTo = function() end, SetFocus = function() end,
            SetText = function() end, Show = function() end
        }
        Component = {PostMessage = function() end, GetFrame = function() return widget end}
        OPTION_GROUP = widget; FRAME = widget; ACCOUNT_INPUT = widget
        PASSWORD_INPUT = widget; LOGINFRAME = widget
        InitMapList = function() end; IsDevAccount = function() return false end
        HideSplash = function() end; OnOpen = function() end
        OnLogin = function() loginCalls = loginCalls + 1 end
        scheduled = {}
        callback = function(fn, ...) table.insert(scheduled, fn) end
    """)
    text = SOURCE.read_text(encoding="utf-8")
    function = text.split("function OnDisplayLogin( no_open )", 1)[1].split("-- handle which login mode", 1)[0]
    lua.execute("function OnDisplayLogin( no_open )" + function)
    lua.globals().OnDisplayLogin(True)
    lua.execute("for _, fn in ipairs(scheduled) do fn() end")
    writes = dict(lua.globals().writes.items())
    assert {key: value for key, value in writes.items() if key != "quickstate.step"} == {
        "quickstate." + key: value for key, value in supplied.items()
    }
    assert lua.globals().loginCalls == 1
    assert writes["quickstate.step"] == ("zone" if "queue" in supplied or "zone" in supplied else "N/A")


def test_normal_login_does_not_submit_a_shared_account():
    # Run the same native-like harness with no quick-login arguments. Its delayed
    # callbacks must never manufacture credentials or attempt authentication.
    lua = pytest.importorskip("lupa.lua51").LuaRuntime(unpack_returned_tuples=True)
    lua.execute("""
        loginCalls = 0; scheduled = {}
        local widget = {ParamTo=function() end, SetFocus=function() end,
            SetText=function() error('Unexpected credentials') end}
        System = {GetLastError=function() end, GetArg=function() end, GetCvar=function() end}
        Component = {PostMessage=function() end}
        OPTION_GROUP=widget; FRAME=widget; ACCOUNT_INPUT=widget; PASSWORD_INPUT=widget
        InitMapList=function() end; HideSplash=function() end; OnOpen=function() end
        OnLogin=function() loginCalls=loginCalls+1 end
        callback=function(fn, ...) table.insert(scheduled, fn) end
    """)
    function = SOURCE.read_text(encoding="utf-8").split("function OnDisplayLogin( no_open )", 1)[1].split("-- handle which login mode", 1)[0]
    lua.execute("function OnDisplayLogin( no_open )" + function)
    lua.globals().OnDisplayLogin(True)
    lua.execute("for _, fn in ipairs(scheduled) do fn() end")
    assert lua.globals().loginCalls == 0

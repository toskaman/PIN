"""Runs testdrive_agent_harness.lua (the offline protocol harness of the TestDrive in-client agent) in both
sandbox modes: with pcall/loadstring and without them (the Firefall UI fallback path).

Uses a ``lua5.1`` executable when one is installed, otherwise Lua 5.1 through lupa.
"""
import shutil
import subprocess
from pathlib import Path

import pytest

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
HARNESS = HERE / "testdrive_agent_harness.lua"
AGENT = ROOT / "client_testdrive" / "system" / "gui" / "lib" / "lib_PINTestDrive.lua"
LUA = shutil.which("lua5.1") or shutil.which("lua51")


class _Exit(Exception):
    pass


def run_with_lupa(mode: str) -> tuple[int, str]:
    lua51 = pytest.importorskip("lupa.lua51")
    runtime = lua51.LuaRuntime(unpack_returned_tuples=True)
    out: list[str] = []
    code: list[int] = []
    g = runtime.globals()
    g.print = lambda *parts: out.append("\t".join(str(p) for p in parts))

    def exit_(status=0):
        code.append(int(status) if not isinstance(status, bool) else (0 if status else 1))
        raise _Exit()

    g.os.exit = exit_
    g.arg = runtime.table_from({1: mode, 2: str(AGENT)})
    try:
        runtime.execute(HARNESS.read_text(encoding="utf-8"))
    except _Exit:
        pass
    except Exception as exc:  # lupa wraps the Python exception raised inside Lua
        if not code:
            raise
        out.append(f"(exit via {type(exc).__name__})")
    return (code[0] if code else 0), "\n".join(out)


@pytest.mark.parametrize("mode", ["pcall", "nopcall"])
def test_agent_harness(mode):
    if LUA:
        proc = subprocess.run([LUA, str(HARNESS), mode, str(AGENT)], capture_output=True, text=True, cwd=ROOT, timeout=120)
        code, out = proc.returncode, proc.stdout + proc.stderr
    else:
        code, out = run_with_lupa(mode)
    assert code == 0, out
    assert "0 failures" in out, out

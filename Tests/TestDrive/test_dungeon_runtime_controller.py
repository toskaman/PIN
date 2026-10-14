"""Execute the new controller's ownership/cleanup loop with fake MCP transport only."""
import ast
import json
from pathlib import Path
from types import SimpleNamespace

import pytest

CONTROLLER = Path(__file__).resolve().parents[2] / 'research/testing/runs/dungeon-authority-20261012/live_control_dungeon_authority_restart.py'


@pytest.mark.parametrize('boot_error', [False, True])
def test_deadline_or_boot_failure_flushes_then_stops_owned_stack(tmp_path, boot_error):
    tree = ast.parse(CONTROLLER.read_text(encoding='utf-8'))
    lifecycle = next(node for node in tree.body if isinstance(node, ast.Try))
    clock = SimpleNamespace(value=0)
    calls = []
    closed = []

    def call(name, args=None, timeout=180):
        calls.append((name, timeout))
        if name == 'stack_start':
            if boot_error:
                raise RuntimeError('simulated startup failure')
            clock.value = 1201
        return {'stub': True}

    namespace = {
        'call': call, 'time': SimpleNamespace(monotonic=lambda: clock.value),
        'OUT': tmp_path, 'record_json': json.dumps,
        'proc': SimpleNamespace(stdin=SimpleNamespace(close=lambda: closed.append('stdin')),
                                wait=lambda timeout: closed.append('wait'), terminate=lambda: closed.append('terminate')),
        'stderr': SimpleNamespace(close=lambda: closed.append('stderr')),
        'subprocess': SimpleNamespace(TimeoutExpired=TimeoutError),
    }
    program = compile(ast.Module(body=[lifecycle], type_ignores=[]), str(CONTROLLER), 'exec')
    if boot_error:
        with pytest.raises(RuntimeError, match='simulated startup failure'):
            exec(program, namespace)
    else:
        exec(program, namespace)
    assert [name for name, _ in calls] == ['stack_start', 'server_eval', 'stack_stop']
    assert calls[-2:] == [('server_eval', 40), ('stack_stop', 40)]
    cleanup = json.loads((tmp_path / 'cleanup.json').read_text(encoding='utf-8'))
    assert cleanup['deadline_reached'] is (not boot_error)
    assert 'mission_flush' in cleanup and 'stack_stop' in cleanup
    assert closed == ['stdin', 'wait', 'stderr']

"""MCP malformed input and rejected route regressions."""
import io
import json
import threading
import urllib.error
import urllib.request
import pytest
from Tools.testdrive import mcp_server as mcp

@pytest.mark.parametrize('message', [None, [], 12, 'ping', {}, {'jsonrpc': '1.0', 'id': 1, 'method': 'ping'}])
def test_invalid_request(message):
    assert mcp.dispatch(message)['error']['code'] == -32600

@pytest.mark.parametrize('params', [[], None, 'bad', {'name': [], 'arguments': {}}, {'name': 'status', 'arguments': []}])
def test_invalid_tool_params(params):
    assert mcp.dispatch({'jsonrpc': '2.0', 'id': 1, 'method': 'tools/call', 'params': params})['error']['code'] == -32602

def test_stdio_survives_invalid_input(monkeypatch):
    monkeypatch.setattr('sys.stdin', io.StringIO('null\n{broken\n{"jsonrpc":"2.0","id":3,"method":"ping"}\n'))
    output = io.StringIO()
    monkeypatch.setattr('sys.stdout', output)
    assert mcp.main_stdio() == 0
    replies = [json.loads(line) for line in output.getvalue().splitlines()]
    assert [r.get('error', {}).get('code') for r in replies] == [-32600, -32700, None]
    assert replies[-1]['id'] == 3

def test_protocol_negotiation():
    reply = mcp.dispatch({'jsonrpc': '2.0', 'id': 1, 'method': 'initialize', 'params': {'protocolVersion': 'unsupported'}})
    assert reply['result']['protocolVersion'] == mcp.PROTOCOL

@pytest.fixture
def http_server():
    server = mcp.make_http_server('127.0.0.1', 0, 'secret')
    worker = threading.Thread(target=server.serve_forever, daemon=True)
    worker.start()
    yield f'http://127.0.0.1:{server.server_address[1]}'
    server.shutdown()
    server.server_close()
    worker.join(timeout=5)

@pytest.mark.parametrize('path', ['/wrong/mcp', '/secret/nope', '/secret/messages?session_id=absent'])
def test_rejected_routes_never_execute(http_server, monkeypatch, path):
    calls = []
    monkeypatch.setitem(mcp.TOOLS, 'mutation', ('mutation', {}, lambda a: calls.append(a)))
    body = {'jsonrpc': '2.0', 'id': 1, 'method': 'tools/call', 'params': {'name': 'mutation', 'arguments': {}}}
    request = urllib.request.Request(http_server + path, data=json.dumps(body).encode())
    with pytest.raises(urllib.error.HTTPError) as exc:
        urllib.request.urlopen(request, timeout=5)
    assert exc.value.code == 404
    assert calls == []

@pytest.mark.parametrize('body', [None, [], [7, {'jsonrpc': '2.0', 'id': 1, 'method': 'ping'}]])
def test_http_invalid_messages(http_server, body):
    request = urllib.request.Request(http_server + '/secret/mcp', data=json.dumps(body).encode())
    with urllib.request.urlopen(request, timeout=5) as response:
        replies = json.loads(response.read())
    first = replies[0] if isinstance(replies, list) else replies
    assert first['error']['code'] == -32600

def test_log_tail_redacts_credentials(tmp_path):
    log = tmp_path / 'console.log'
    log.write_text('--testdrive_token=private https://local/?token=private&ok=1 X-TestDrive-Token: private\n', encoding='utf-8')
    result = mcp._tail(log, 100, None)
    assert 'private' not in result
    assert result.count('[REDACTED]') == 3

def test_stdio_preserves_unicode_on_legacy_windows_encoding(monkeypatch):
    # Real Windows redirected stdio can be cp1252; JSON must stay valid UTF-8-compatible bytes.
    raw = io.BytesIO()
    output = io.TextIOWrapper(raw, encoding='cp1252', errors='strict')
    monkeypatch.setattr('sys.stdout', output)
    monkeypatch.setitem(mcp.TOOLS, 'unicode', ('unicode', {}, lambda a: '\ufffd Firefall \u4e16\u754c'))
    mcp.handle({'jsonrpc': '2.0', 'id': 7, 'method': 'tools/call', 'params': {'name': 'unicode'}})
    reply = json.loads(raw.getvalue().decode('utf-8'))
    assert reply['id'] == 7
    assert reply['result']['content'][0]['text'] == '\ufffd Firefall \u4e16\u754c'

@pytest.mark.parametrize('which,project,prefix', [('server', 'GameServer', 'master'), ('matrix', 'MatrixServer', 'matrix')])
def test_logs_select_newer_owned_build_output(tmp_path, monkeypatch, which, project, prefix):
    import os
    monkeypatch.setattr(mcp, 'ROOT', tmp_path)
    monkeypatch.delenv(f'PIN_{which.upper()}_LOG_PATH', raising=False)
    rootlog = tmp_path / 'logs' / (prefix + '_20261003.log')
    binlog = tmp_path / 'UdpHosts' / project / 'bin' / 'Release' / 'net9.0' / 'logs' / (prefix + '_20261004.log')
    rootlog.parent.mkdir(parents=True)
    binlog.parent.mkdir(parents=True)
    rootlog.write_text('historical root', encoding='utf-8')
    binlog.write_text('current build --testdrive_token=private', encoding='utf-8')
    os.utime(rootlog, ns=(100, 100))
    os.utime(binlog, ns=(200, 200))
    assert mcp.t_logs({'which': which}) == 'current build --testdrive_token=[REDACTED]'
    assert rootlog.read_text(encoding='utf-8') == 'historical root'
    os.utime(rootlog, ns=(300, 300))
    assert mcp.t_logs({'which': which}) == 'historical root'


def test_explicit_log_override_wins_and_still_redacts(tmp_path, monkeypatch):
    override = tmp_path / 'chosen.log'
    override.write_text('chosen ?token=private', encoding='utf-8')
    monkeypatch.setenv('PIN_MATRIX_LOG_PATH', str(override))
    assert mcp.t_logs({'which': 'matrix'}) == 'chosen ?token=[REDACTED]'


@pytest.mark.parametrize('failure', ['launch', 'world'])
def test_tool_runtime_failure_returns_error_without_breaking_http(http_server, monkeypatch, failure):
    from Tools.testdrive.launcher import LaunchError
    from Tools.testdrive.session import ScenarioBlocked

    error = LaunchError('hub occupied; use status to attach') if failure == 'launch' else ScenarioBlocked('no world session')

    def fail(_arguments):
        raise error

    monkeypatch.setitem(mcp.TOOLS, 'failure', ('runtime failure', {}, fail))
    body = {'jsonrpc': '2.0', 'id': 91, 'method': 'tools/call', 'params': {'name': 'failure', 'arguments': {}}}
    request = urllib.request.Request(http_server + '/secret/mcp', data=json.dumps(body).encode())
    with urllib.request.urlopen(request, timeout=5) as response:
        reply = json.loads(response.read())
    assert reply['id'] == 91
    assert reply['result']['isError'] is True
    assert str(error) in reply['result']['content'][0]['text']
    request = urllib.request.Request(http_server + '/secret/mcp', data=json.dumps({'jsonrpc': '2.0', 'id': 92, 'method': 'ping'}).encode())
    with urllib.request.urlopen(request, timeout=5) as response:
        assert json.loads(response.read()) == {'jsonrpc': '2.0', 'id': 92, 'result': {}}


@pytest.mark.parametrize('stage', ['server', 'client', 'world'])
def test_failed_stack_start_cleans_owned_processes_and_can_retry(monkeypatch, tmp_path, stage):
    from Tools.testdrive import launcher, session

    owned = []

    class Stack:
        def __init__(self, *_args, **_kwargs):
            self.processes = []
            self.stopped = False
            self.hub = object()
            owned.append(self)

        def start_servers(self, _timeout):
            if stage == 'server':
                raise launcher.LaunchError('partial server startup failed')

        def start_client(self):
            if stage == 'client':
                raise launcher.LaunchError('client missing')

        def stop(self):
            self.stopped = True

    def no_world(*_args, **_kwargs):
        raise session.ScenarioBlocked('no world session')

    monkeypatch.setattr(launcher, 'Stack', Stack)
    monkeypatch.setattr(session, 'wait_world_session', no_world)
    monkeypatch.setattr(mcp, 'ROOT', tmp_path)
    monkeypatch.setattr(mcp, '_stack', None)
    with pytest.raises((launcher.LaunchError, session.ScenarioBlocked)):
        mcp.t_stack_start({'client': True})
    assert owned[0].stopped is True
    assert mcp._stack is None
    stage = 'success'
    result = mcp.t_stack_start({'client': False})
    assert 'servers' in result
    assert mcp._stack is owned[1]
    mcp.t_stack_stop({})
    assert owned[1].stopped is True

"""Native prod1962 argument contract: every option is a single --key=value token."""
from pathlib import Path

from Tools.testdrive.launcher import Stack


def test_native_client_options_use_equals_and_preserve_spaces():
    stack = Stack(root=Path("."), host="127.0.0.1", port=4501, token="test-token",
                  client_args=("--account=Release Tester",))
    assert stack.client_argv(Path("Game"))[1:] == [
        "--host=127.0.0.1", "--queue=Open World",
        "--testdrive=http://127.0.0.1:4501", "--testdrive_token=test-token",
        "--account=Release Tester",
    ]


def test_native_client_options_omit_queue_when_disabled():
    argv = Stack(root=Path("."), queue=None, token="test-token").client_argv(Path("Game"))
    assert not any(arg.startswith("--queue=") for arg in argv)


class _Proc:
    def __init__(self):
        self.killed = False
        self.pid = 1

    def poll(self):
        return 0 if self.killed else None

    def kill(self):
        self.killed = True

    def wait(self, timeout=None):
        return 0


def test_restart_servers_kills_everything_and_relaunches_on_the_same_hub(monkeypatch):
    """Round 27 (dungeon.matrix SERVER_RESTART): same port/token, servers then client relaunched."""
    stack = Stack(root=Path("."), port=4502, token="restart-token", log=lambda _t: None)
    old = [("webhost", _Proc()), ("gameserver", _Proc()), ("client", _Proc())]
    stack.processes = list(old)
    calls = []
    monkeypatch.setattr(Stack, "start_servers", lambda self, timeout=120.0: calls.append("servers") or self.hub)
    monkeypatch.setattr(Stack, "start_client", lambda self: calls.append("client"))
    monkeypatch.setattr("Tools.testdrive.hub.Hub.alive", lambda self: False)
    hub = stack.restart_servers()
    assert all(p.killed for _n, p in old)
    assert calls == ["servers", "client"]
    assert stack.server_restarts == 1 and stack.client_log_name == "client.1.stdout.log"
    assert hub.url.endswith(":4502/testdrive/v1")

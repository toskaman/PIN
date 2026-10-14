from types import SimpleNamespace
from unittest.mock import Mock

import pytest

from Tools.testdrive import mcp_server, session


def test_restart_waits_for_replacement_agent(monkeypatch):
    old = {'id': 'old', 'uiset': 'MainUI'}
    new = {'id': 'new', 'uiset': 'MainUI'}
    hub = SimpleNamespace(agents=Mock(side_effect=[[old], [old], [new, old]]))
    stack = SimpleNamespace(hub=hub, restart_client=Mock())
    monkeypatch.setattr(mcp_server, '_stack', stack)
    monkeypatch.setattr(mcp_server.time, 'sleep', lambda _: None)
    wait = Mock(return_value=('char:123', '123', '123', 'Test'))
    monkeypatch.setattr(session, 'wait_world_session', wait)
    assert mcp_server.t_client_restart({'world_timeout': 10})['in_world']['guid'] == '123'
    assert hub.agents.call_count == 3
    assert wait.call_args.args[2] == 'agent:new'
    stack.restart_client.assert_called_once()


def test_restart_does_not_accept_old_agent_on_timeout(monkeypatch):
    hub = SimpleNamespace(agents=lambda: [{'id': 'old', 'uiset': 'MainUI'}])
    monkeypatch.setattr(mcp_server, '_stack', SimpleNamespace(hub=hub, restart_client=Mock()))
    wait = Mock()
    monkeypatch.setattr(session, 'wait_world_session', wait)
    with pytest.raises(session.ScenarioBlocked, match='replacement MainUI agent'):
        mcp_server.t_client_restart({'world_timeout': 0})
    wait.assert_not_called()

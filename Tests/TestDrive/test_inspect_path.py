from unittest.mock import Mock

from Tools.testdrive.hub import Hub


def test_inspect_property_path_is_sent_as_query(monkeypatch):
    hub = Hub('http://127.0.0.1:4499/testdrive/v1', 'test-token')
    request = Mock(return_value={'value': 2})
    monkeypatch.setattr(hub, 'request', request)
    assert hub.inspect(root='character', path='ElitePoints')['value'] == 2
    assert request.call_args.args[0] == 'GET'
    assert request.call_args.args[2]['path'] == 'ElitePoints'

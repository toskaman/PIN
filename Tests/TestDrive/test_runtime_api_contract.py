"""Offline truth checks; these do not certify a native support-image artifact."""
from Tools.testdrive import mcp_server


def test_screenshot_description_discloses_support_event_and_missing_file_guarantee():
    description = mcp_server.TOOLS['screenshot'][0]
    assert 'ON_SUPPORT_SCREENSHOT' in description
    assert 'does not guarantee a saved file' in description
    assert 'may time out' in description


def test_static_capabilities_direct_runtime_queries_without_claiming_file_capture():
    report = mcp_server.t_qa_capabilities({})
    runtime = report['client_runtime_apis']
    assert 'runtime_apis' in runtime['inventory']
    assert 'may be unavailable' in runtime['console']
    assert runtime['screenshot_file_output_guaranteed'] is False
    assert report['validation'] == 'STATIC_ONLY_NOT_RUNTIME_CERTIFIED'


def test_file_watch_request_uses_valid_dimensions_and_preserves_attribution(monkeypatch):
    class FakeHub:
        def agents(self):
            return [{'id': 'owned'}]

        def call_client(self, op, args, target, timeout):
            assert op == 'screenshot'
            assert args == {'width': 1280, 'height': 720}
            assert target == 'agent:owned'
            return {'request_submitted': True, 'file_output_guaranteed': False}

    def fake_acquire(trigger, directories, **options):
        return {'trigger_result': trigger(), 'evidence': {'path': 'fake-fixture.png'},
                'fresh': True, 'stable': True, 'reviewed': False}

    monkeypatch.setattr(mcp_server, 'hub', lambda: FakeHub())
    monkeypatch.setattr('Tools.testdrive.evidence.acquire_screenshot', fake_acquire)
    result = mcp_server.t_screenshot({'target': 'agent:owned', 'directories': ['isolated-fixture']})
    assert result.metadata['trigger_contract']['file_output_guaranteed'] is False
    assert 'does not prove target identity' in result.metadata['attribution']
    assert result.metadata['reviewed'] is False

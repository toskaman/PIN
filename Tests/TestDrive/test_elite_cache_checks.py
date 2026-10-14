import pytest

from test_orchestrator import hub_env, run, statuses


@pytest.mark.parametrize('fault', ['uninitialized', 'rank_mismatch', 'missing_frame'])
def test_elite_scenario_detects_native_cache_faults(hub_env, tmp_path, monkeypatch, fault):
    _hub, agent, client = hub_env
    original = agent.call

    def faulty_call(fn, args):
        if fn == 'Player.GetEliteLevelsInfo_Init' and fault == 'uninitialized':
            return True, [{'levels_per_rare': 0, 'award_frame_min_level': 0, 'revert_cost': 0, 'reroll_cost': 0}]
        if fn == 'Player.GetEliteLevelsInfo_All' and fault == 'rank_mismatch':
            return True, [{'current_level': 7, 'current_xp': 0}]
        if fn == 'Player.GetEliteLevelsInfo_All' and fault == 'missing_frame':
            return False, 'Failed to find the current battleframe in the elitelevels cache'
        return original(fn, args)

    monkeypatch.setattr(agent, 'call', faulty_call)
    summary = run(client, tmp_path, patterns=('tandem.elite_cache',))
    assert statuses(summary) == {'tandem.elite_cache': 'FAIL'}

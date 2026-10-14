"""Exhaustive runs must distinguish attempted, skipped and executed records."""
from types import SimpleNamespace
import pytest
from Tools.testdrive.scenarios import exhaustive
from Tools.testdrive.session import ScenarioBlocked, ScenarioFailed

class SweepProbe:
    def __init__(self, rows, ids=(1, 2), params=None):
        self.player = '*'
        self.params = params or {}
        self.checks = []
        self.notes = []
        self.failed = False
        self.hub = SimpleNamespace(catalog=lambda kind: {'ids': ids}, sweep=lambda *a, **k: {'results': rows})
    def param(self, name, default):
        return self.params.get(name, default)
    def require(self, ok, name, detail=''):
        if not ok:
            raise ScenarioFailed(name)
    def check(self, ok, name, detail='', **evidence):
        self.checks.append((bool(ok), name))
        self.failed |= not bool(ok)
    def note(self, text, **evidence):
        self.notes.append((text, evidence))
    def mark(self, *a, **k):
        return 1
    def progress(self, *a):
        pass
    def sleep(self, *a):
        pass

def probe(monkeypatch, rows, **kwargs):
    monkeypatch.setattr(exhaustive, '_client_alive', lambda td: (True, ''))
    return SweepProbe(rows, **kwargs)

def test_skipped_rows_block_complete_sweep(monkeypatch):
    td = probe(monkeypatch, [{'id': 1, 'ok': True}, {'id': 2, 'ok': True, 'skipped': 'zone transition'}],
               params={'run_hazards': False})
    with pytest.raises(ScenarioBlocked, match='1 ability ids remain untested'):
        exhaustive._sweep(td, 'ability', 2)
    assert not td.failed
    assert td.notes[-1][1]['exercised_ids'] == [1]
    assert td.notes[-1][1]['skipped_ids'] == [2]

def test_duplicate_rows_cannot_cover_missing_id(monkeypatch):
    td = probe(monkeypatch, [{'id': 1, 'ok': True}, {'id': 1, 'ok': True}])
    exhaustive._sweep(td, 'ability', 2)
    assert (False, 'every ability id has an outcome') in td.checks

def test_actual_failure_remains_failure_when_other_ids_skipped(monkeypatch):
    td = probe(monkeypatch, [{'id': 1, 'ok': False, 'outcome': 'Halt'}, {'id': 2, 'ok': True, 'skipped': 'no ability chain'}])
    exhaustive._sweep(td, 'ability', 2)
    assert td.failed
    assert (False, 'every ability executes successfully') in td.checks

def test_zero_batch_refused_instead_of_hanging(monkeypatch):
    td = probe(monkeypatch, [], params={'batch': 0})
    with pytest.raises(ScenarioFailed, match='batch size'):
        exhaustive._sweep(td, 'ability', 2)

def test_machine_without_position_cannot_pass(monkeypatch):
    td = probe(monkeypatch, [])
    td.hub.interactables = lambda player: [{'entity_id': 1, 'position': None}]
    with pytest.raises(ScenarioFailed, match='at least one machine'):
        exhaustive.all_machines(td)
    assert (False, 'every machine has a usable position') in td.checks

def test_truncated_catalog_cannot_be_certified(monkeypatch):
    td = probe(monkeypatch, [{'id': 1, 'ok': True}], ids=(1,))
    td.hub.catalog = lambda kind: {'ids': [1], 'total': 38119}
    with pytest.raises(ScenarioFailed, match='every unique static DB id'):
        exhaustive._sweep(td, 'item', 50)

def test_catalog_duplicate_ids_rejected(monkeypatch):
    td = probe(monkeypatch, [], ids=(1, 1))
    with pytest.raises(ScenarioFailed, match='every unique static DB id'):
        exhaustive._sweep(td, 'item', 50)

def test_explicit_limited_sweep_labels_sample(monkeypatch):
    td = probe(monkeypatch, [{'id': 1, 'ok': True}], params={'limit': 1})
    exhaustive._sweep(td, 'item', 50)
    assert not td.failed
    assert any('SAMPLE ONLY' in text for text, _ in td.notes)


def test_zone_hazards_run_last_and_return_to_the_zone(monkeypatch):
    """2026-10-04: zone-changing ids are run one by one at the end with allow_hazards, then the character is sent
    back to zone 448; they no longer leave the sweep BLOCKED."""
    rows = [{'id': 1, 'ok': True}, {'id': 2, 'ok': True, 'skipped': 'zone transition'}]
    td = probe(monkeypatch, rows)
    admin = []

    def sweep(player, kind, ids=None, allow_hazards=False, **k):
        if allow_hazards:
            return {'results': [{'id': ids[0], 'ok': True, 'left_zone': True, 'outcome': 'zone change'}]}
        return {'results': rows}
    td.hub.sweep = sweep
    td.hub.admin = lambda player, cmd: admin.append(cmd)
    td.client_target = None
    monkeypatch.setattr('Tools.testdrive.session.wait_world_session', lambda *a, **k: ('t', '*', 'g', 'n'))
    exhaustive._sweep(td, 'ability', 2)
    assert admin == ['zone 448']
    assert not td.failed

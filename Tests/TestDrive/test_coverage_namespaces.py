"""Coverage must not confuse controller views sharing names across namespaces."""
import json
from pathlib import Path
from Tools.testdrive import coverage as cov

ROOT = Path(__file__).resolve().parents[2]

def test_controller_universe_preserves_namespace(tmp_path):
    folder = tmp_path / cov.CONTROLLERS_DIR
    folder.mkdir(parents=True)
    for namespace in ('Character', 'Vehicle', 'Turret'):
        (folder / (namespace + '.cs')).write_text(
            '[Typecode(Gss' + namespace + 'View.BaseController)]\n'
            '[MessageID(1)] public void SharedCommand() {}', encoding='utf-8')
    assert cov.universe_server_handlers(tmp_path) == {
        'Character.BaseController.SharedCommand', 'Vehicle.BaseController.SharedCommand', 'Turret.BaseController.SharedCommand'}

def test_legacy_ambiguous_timeline_cannot_cover_any_qualified_view(tmp_path):
    folder = tmp_path / cov.CONTROLLERS_DIR
    folder.mkdir(parents=True)
    for namespace in ('Character', 'Vehicle', 'Turret'):
        (folder / (namespace + '.cs')).write_text(
            '[Typecode(Gss' + namespace + 'View.BaseController)]\n'
            '[MessageID(1)] public void SharedCommand() {}', encoding='utf-8')
    run = tmp_path / 'run'
    run.mkdir()
    (run / 'run.json').write_text('{}', encoding='utf-8')
    rows = [{'seq': 1, 'src': 'wire', 'kind': 'c2s:BaseController.SharedCommand', 'data': {'handled': True}},
            {'seq': 2, 'src': 'wire', 'kind': 'c2s:Vehicle.BaseController.SharedCommand', 'data': {'handled': True}}]
    (run / 'timeline.jsonl').write_text('\n'.join(json.dumps(row) for row in rows), encoding='utf-8')
    category = cov.build([run], tmp_path)['categories']['server.handlers']
    assert category['covered'] == 1
    assert category['unknown'] == ['BaseController.SharedCommand']
    assert category['missing'] == ['Character.BaseController.SharedCommand', 'Turret.BaseController.SharedCommand']

def test_sample_pass_cannot_certify_full_feature(tmp_path):
    run = tmp_path / 'run'
    run.mkdir()
    scenario = {'id': 'exhaustive.all_items', 'status': 'PASS', 'covers': ['all.item'],
                'notes': [{'data': {'sample': True, 'selected': 2, 'catalog_total': 38119}}]}
    (run / 'run.json').write_text(json.dumps({'scenarios': [scenario]}), encoding='utf-8')
    observed = cov.build([run], ROOT)['categories']['features']['observed']
    assert 'all.item' not in observed
    assert observed == {'sampled.item': 1}

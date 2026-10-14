"""Report completed native exports and pending installed binaries without claiming completeness."""
import argparse
import hashlib
import json
from pathlib import Path


def snapshot(run):
    run = Path(run)
    corpus = json.loads((run / 'corpus-expanded' / 'summary.json').read_text())
    records = [json.loads(line) for line in (run / 'corpus-expanded' / 'manifest.jsonl').read_text().splitlines()]
    native = [dict(json.loads(path.read_text()), folder=str(path.parent.relative_to(run)))
              for path in sorted((run / 'native').glob('*/summary.json'))]
    hashes = {record['sha256'] for record in native}
    pending = [record for record in records if record['source'].startswith('system/bin/')
               and record['status'] == 'PE_INDEXED_DECOMPILATION_PENDING' and record['sha256'] not in hashes]
    sdb = json.loads((run / 'sdb' / 'manifest.json').read_text(encoding='utf-8-sig'))
    result = dict(inventory=corpus, sdb=sdb, native_complete=native, native_pending=pending,
                  native_functions=sum(record['functions_exported'] for record in native),
                  native_failures=sum(record['failed'] for record in native),
                  all_game_information_recovered=False, original_native_source_recovered=False)
    root = Path(corpus['source_root'])
    original = root / 'system/bin/FirefallClient.exe.pre_steam_patch'
    original_bytes = original.read_bytes()
    variants = []
    for name in ('FirefallClient.exe', 'FirefallClient.exe.pre_rh_patch'):
        path = original.with_name(name)
        data = path.read_bytes()
        variants.append(dict(source=str(path), sha256=hashlib.sha256(data).hexdigest(),
                             reference=str(original), reference_sha256=hashlib.sha256(original_bytes).hexdigest(),
                             same_size=len(data) == len(original_bytes),
                             differences=[dict(file_offset=i, reference=a, variant=b)
                                          for i, (a, b) in enumerate(zip(original_bytes, data)) if a != b],
                             pristine_retail_verified=False))
    result['local_core_variants'] = variants
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run')
    parser.add_argument('output')
    args = parser.parse_args()
    output = Path(args.output)
    if output.exists():
        raise FileExistsError('Use a new snapshot filename to preserve evidence')
    report = snapshot(args.run)
    output.write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps({key: report[key] for key in ('native_functions', 'native_failures')}))
    print(f"Completed native programs: {len(report['native_complete'])}; pending binary paths: {len(report['native_pending'])}")

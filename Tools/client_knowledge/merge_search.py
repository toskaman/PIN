"""Create a new search database combining exact text, all SDB rows and completed code exports."""
import argparse
import json
from pathlib import Path
import sqlite3

def build(run, output):
    run, output = Path(run), Path(output)
    if output.exists() or output.with_suffix('.coverage.json').exists():
        raise FileExistsError('preserve prior index; use a new output name')
    source_path = run/'corpus-expanded/knowledge.sqlite'
    source = sqlite3.connect(f'{source_path.resolve().as_uri()}?mode=ro', uri=True)
    database = sqlite3.connect(output)
    source.backup(database)
    source.close()
    records_path = run/'corpus-expanded/manifest.jsonl'
    records = [json.loads(line) for line in records_path.read_text(encoding='utf-8').splitlines()] if records_path.exists() else []
    managed_provenance = {r['source'].replace('/','_'):r['sha256'] for r in records if r['status']=='MANAGED_IL_DECOMPILATION_PENDING'}
    exported_hashes = set()
    report = {'sdb_rows':0, 'native_functions':0, 'native_failures':0, 'managed_source_files':0,
              'native_complete_programs':[], 'native_pending_programs':[],
              'all_game_information_recovered':False, 'opaque_assets_fully_decoded':False}
    try:
        manifest = json.loads((run/'sdb/manifest.json').read_text(encoding='utf-8-sig'))
        names = json.loads((run/'sdb/verified-table-names.json').read_text(encoding='utf-8-sig'))
        for table in manifest['table_manifest']:
            name = names[str(table['Id'])]
            count = 0
            with (run/'sdb'/table['file']).open(encoding='utf-8-sig') as stream:
                for line in stream:
                    record = json.loads(line)
                    if record['index'] != count:
                        raise ValueError('SDB row index gap')
                    database.execute('INSERT INTO documents VALUES(?,?,?,?)',
                        (f'SDB/{name}/row-{count}', manifest['sha256'], 'SDB_RAW_ORDERED_COLUMNS', name+' '+line))
                    count += 1
            if count != table['rows']:
                raise ValueError(f'SDB row count mismatch: {name}')
            report['sdb_rows'] += count
            database.commit()
        native_root = run/'native'
        if native_root.exists():
            for folder in sorted(native_root.iterdir()):
                if not folder.is_dir():
                    continue
                summary_path = folder/'summary.json'
                if not summary_path.exists():
                    report['native_pending_programs'].append(folder.name)
                    continue
                summary = json.loads(summary_path.read_text(encoding='utf-8'))
                count = failed = 0
                for file in sorted(folder.glob('functions-*.jsonl')):
                    with file.open(encoding='utf-8') as stream:
                        for line in stream:
                            record = json.loads(line)
                            ok = record['status']=='DECOMPILED'
                            text = record['name']+' '+record.get('signature_inferred','')+' '+record.get('error','')+' '+record['pseudocode']
                            if not ok:
                                text += '\n'+record['assembly']
                            database.execute('INSERT INTO documents VALUES(?,?,?,?)',
                                (f"system/bin/{summary['program']}@{record['address']}", summary['sha256'],
                                 'NATIVE_DECOMPILED' if ok else 'NATIVE_ASSEMBLY_ONLY', text))
                            count += 1
                            failed += not ok
                if count != summary['functions_exported'] or failed != summary['failed']:
                    raise ValueError('native export denominator mismatch')
                report['native_functions'] += count
                report['native_failures'] += failed
                exported_hashes.add(summary['sha256'])
                report['native_complete_programs'].append({'folder':folder.name,'exported':count,'failed':failed})
                database.commit()
        for file in sorted((run/'managed').rglob('*.cs')) if (run/'managed').exists() else []:
            relative = file.relative_to(run/'managed')
            sha256 = managed_provenance[relative.parts[0]]
            database.execute('INSERT INTO documents VALUES(?,?,?,?)',
                ('MANAGED/'+relative.as_posix(), sha256, 'MANAGED_DECOMPILED', file.read_text(encoding='utf-8-sig')))
            report['managed_source_files'] += 1
        report['native_pending_programs'].extend(r['source'] for r in records
            if r['source'].startswith('system/bin/') and r['status']=='PE_INDEXED_DECOMPILATION_PENDING' and r['sha256'] not in exported_hashes)
        database.commit()
        report['documents'] = database.execute('SELECT count(*) FROM documents').fetchone()[0]
        output.with_suffix('.coverage.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
        return report
    finally:
        database.close()

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run'); parser.add_argument('output')
    args = parser.parse_args()
    print(json.dumps(build(args.run,args.output), indent=2))

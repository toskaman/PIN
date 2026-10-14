"""Publish new searchable evidence after the owned Flash job, preserving all previous indexes."""
import argparse
import json
from pathlib import Path
import sqlite3
import time

from code_index import build as build_code
from coverage_snapshot import snapshot
from finish_extraction import process_exited
from merge_search import build as build_search


def publish(run,flash_pid):
    run=Path(run)
    status_path=run/'ENRICHED_ARCHIVE_STATUS.json'
    output=run/'search-enriched.sqlite'
    code_output=run/'code-v2.sqlite'
    if status_path.exists() or output.exists() or code_output.exists():
        raise FileExistsError('Preserve prior enriched outputs')
    flash_summary=run/'native/FlashNoConstPropV2/summary.json'
    deadline=time.monotonic()+24*3600
    while not flash_summary.exists() and not process_exited(flash_pid):
        if time.monotonic()>=deadline:
            status_path.write_text(json.dumps(dict(status='INCOMPLETE_TIMEOUT',all_game_information_recovered=False)))
            return 2
        time.sleep(15)
    coverage=build_search(run,output)
    code_coverage=build_code(run,code_output)
    database=sqlite3.connect(output)
    extra_counts={}
    try:
        def insert(source,sha,kind,content):
            database.execute('INSERT INTO documents VALUES(?,?,?,?)',(source,sha,kind,content))
            extra_counts[kind]=extra_counts.get(kind,0)+1

        seen=set()
        for summary_path in sorted((run/'retry').glob('*/summary.json')):
            summary=json.loads(summary_path.read_text())
            with (summary_path.parent/'retry-functions.jsonl').open(encoding='utf-8') as stream:
                for line in stream:
                    row=json.loads(line);key=(summary['sha256'],row['address'])
                    if row['status']=='DECOMPILED' and key not in seen:
                        insert(f"system/bin/{summary['program']}@{row['address']}/retry",summary['sha256'],
                               'NATIVE_RETRY_DECOMPILED',row['name']+' '+row['pseudocode'])
                        seen.add(key)
        for summary_path in sorted((run/'references').glob('*/summary.json')):
            summary=json.loads(summary_path.read_text())
            with (summary_path.parent/'strings.jsonl').open(encoding='utf-8') as stream:
                for line in stream:
                    row=json.loads(line)
                    insert(f"system/bin/{summary['program']}@{row['address']}/references",summary['sha256'],
                           'NATIVE_STRING_REFERENCES',line)
        for folder,kind in [('assets-v1','ASSET_PARTIAL_METADATA'),('terrain-v2','TERRAIN_BLOCK_METADATA')]:
            with (run/folder/'manifest.jsonl').open(encoding='utf-8') as stream:
                for line in stream:
                    row=json.loads(line);insert(row['source'],row['sha256'],kind,line)
        sdb_sha=json.loads((run/'sdb/manifest.json').read_text(encoding='utf-8-sig'))['sha256']
        columns=json.loads((run/'sdb/hash-verified-column-names.json').read_text())
        for table in columns['tables']:
            insert('SDB/'+table['name']+'/columns',sdb_sha,'SDB_HASH_MATCHED_COLUMN_NAMES',json.dumps(table))
        for row in json.loads((run/'api-native-links.json').read_text())['rows']:
            insert(row['source']+'@'+str(row['image_address'])+'/api',row['sha256'],'NATIVE_API_REFERENCES',json.dumps(row))
        policy_path=run/'flash-no-const-prop-v2-policy.json'
        if policy_path.exists():
            policy=json.loads(policy_path.read_text())
            insert('system/bin/Plugins/'+policy['program']+'/analysis-policy',policy['sha256'],
                   'NATIVE_ANALYSIS_LIMITATION',json.dumps(policy))
        database.commit()
        integrity=database.execute('PRAGMA integrity_check').fetchall()
        missing_hashes=database.execute('SELECT count(*) FROM documents WHERE length(sha256)!=64').fetchone()[0]
        documents=database.execute('SELECT count(*) FROM documents').fetchone()[0]
        if integrity!=[('ok',)] or missing_hashes:
            raise ValueError('Enriched index failed integrity/provenance checks')
    finally:
        database.close()
    final_coverage=snapshot(run)
    (run/'coverage-enriched.json').write_text(json.dumps(final_coverage,indent=2),encoding='utf-8')
    report=dict(status='PUBLISHED_WITH_EXPLICIT_LIMITATIONS',search_index=str(output),code_index=str(code_output),
                documents=documents,base_coverage=coverage,code_coverage=code_coverage,
                extra_documents=extra_counts,flash_exported=flash_summary.exists(),
                all_game_information_recovered=False,opaque_assets_fully_decoded=False,
                sqlite_integrity=integrity,missing_source_hashes=missing_hashes)
    status_path.write_text(json.dumps(report,indent=2),encoding='utf-8')
    print(json.dumps(report,indent=2),flush=True)
    return 0


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('run');parser.add_argument('--flash-pid',type=int,required=True)
    args=parser.parse_args();raise SystemExit(publish(args.run,args.flash_pid))

"""Fast static dialog/text/lipsync joins, preserving raw SDB columns and separate language evidence."""
import argparse
import collections
import json
from pathlib import Path
import sqlite3


def build(run, output):
    run, output=Path(run), Path(output)
    if output.exists(): raise FileExistsError('Preserve previous dialog reference')
    mapping=json.loads((run/'sdb/hash-verified-column-names.json').read_text())
    manifest=json.loads((run/'sdb/manifest.json').read_text(encoding='utf-8-sig'))
    tables={t['name']:t for t in mapping['tables']}
    c=sqlite3.connect(output)
    c.executescript('''CREATE TABLE dialogs(id INTEGER PRIMARY KEY,text_id INTEGER,row_ordinal INTEGER,values_json TEXT);
        CREATE TABLE localized(id INTEGER PRIMARY KEY,row_ordinal INTEGER,values_json TEXT);
        CREATE TABLE lipsync(dialog_id INTEGER,container_source TEXT,packed_sha256 TEXT,metadata_path TEXT,details_json TEXT);
        CREATE INDEX lipsync_dialog ON lipsync(dialog_id);
        CREATE TABLE provenance(key TEXT PRIMARY KEY,value TEXT);''')
    counts=collections.Counter()
    try:
        for name, target in [('dbdialogdata::DialogScript','dialogs'),('dblocalization::LocalizedText','localized')]:
            table=tables[name]; names=[col['name'] if col['verified_hash_match'] else 'column-'+str(col['Id']) for col in table['columns']]
            if len(set(names))!=len(names) or 'id' not in names: raise ValueError('Ambiguous/missing SDB id columns')
            with (run/'sdb'/f"table-{table['table_id']}.jsonl").open(encoding='utf-8-sig') as stream:
                for line in stream:
                    row=json.loads(line)
                    if len(row['values'])!=len(names): raise ValueError('SDB row/schema column count mismatch')
                    values=dict(zip(names,row['values']))
                    if target=='dialogs': c.execute('INSERT INTO dialogs VALUES(?,?,?,?)',(values['id'],values['text_id'],row['index'],json.dumps(values)))
                    else: c.execute('INSERT INTO localized VALUES(?,?,?)',(values['id'],row['index'],json.dumps(values)))
                    counts[target]+=1
        assets=sqlite3.connect(f'{(run/"assets-v6.sqlite").resolve().as_uri()}?mode=ro',uri=True)
        for source, identifier, sha, metadata, details in assets.execute("SELECT container_source,identifier,sha256,metadata_path,details FROM contained WHERE kind='LIPSYNC_DIALOG'"):
            c.execute('INSERT INTO lipsync VALUES(?,?,?,?,?)',(int(identifier),source,sha,metadata,details)); counts['lipsync_entries']+=1
        assets.close()
        provenance=dict(sdb_sha256=manifest['sha256'],tables={n:tables[n]['table_id'] for n in ('dbdialogdata::DialogScript','dblocalization::LocalizedText')},
                        asset_lookup='assets-v6.sqlite', native_language_order=json.loads((run/'lpf-native-language-order-v1.json').read_text()),
                        gameplay_semantics_validated=False)
        c.execute('INSERT INTO provenance VALUES(?,?)',('sources',json.dumps(provenance)))
        counts['lipsync_entries_with_dialog_row']=c.execute('SELECT count(*) FROM lipsync JOIN dialogs ON lipsync.dialog_id=dialogs.id').fetchone()[0]
        counts['lipsync_entries_without_dialog_row']=counts['lipsync_entries']-counts['lipsync_entries_with_dialog_row']
        counts['dialogs_with_lipsync']=c.execute('SELECT count(*) FROM dialogs WHERE EXISTS(SELECT 1 FROM lipsync WHERE lipsync.dialog_id=dialogs.id)').fetchone()[0]
        counts['dialogs_with_localized_text']=c.execute('SELECT count(*) FROM dialogs JOIN localized ON dialogs.text_id=localized.id').fetchone()[0]
        counts['dialogs_without_localized_text']=counts['dialogs']-counts['dialogs_with_localized_text']
        c.commit(); integrity=c.execute('PRAGMA integrity_check').fetchall()
        if integrity!=[('ok',)]: raise ValueError('Dialog reference integrity failed')
        summary=dict(counts=dict(counts),sqlite_integrity=integrity,gameplay_semantics_validated=False,
                     missing_static_lipsync_does_not_prove_runtime_defect=True)
        output.with_suffix('.coverage.json').write_text(json.dumps(summary,indent=2),encoding='utf-8'); return summary
    finally: c.close()


def lookup(database, identifier):
    if not isinstance(identifier,int) or not 0<=identifier<=0xffffffff: raise ValueError('Dialog id must be uint32')
    c=sqlite3.connect(f'{Path(database).resolve().as_uri()}?mode=ro',uri=True)
    try:
        row=c.execute('SELECT row_ordinal,text_id,values_json FROM dialogs WHERE id=?',(identifier,)).fetchone()
        if row is None: return None
        provenance=json.loads(c.execute("SELECT value FROM provenance WHERE key='sources'").fetchone()[0])
        languages={entry['lpf_index']:entry['code'] for entry in provenance['native_language_order']['entries']}
        localized=c.execute('SELECT row_ordinal,values_json FROM localized WHERE id=?',(row[1],)).fetchone()
        lipsync=[]
        for source, sha, path, details in c.execute('SELECT container_source,packed_sha256,metadata_path,details_json FROM lipsync WHERE dialog_id=? ORDER BY container_source',(identifier,)):
            index=int(Path(source).stem)
            lipsync.append(dict(container_source=source,native_language=languages.get(index),lpf_index=index,
                                packed_sha256=sha,metadata_path=path,details=json.loads(details)))
        return dict(dialog_id=identifier,dialog_row_ordinal=row[0],dialog_values=json.loads(row[2]),
                    localized_text=dict(row_ordinal=localized[0],values=json.loads(localized[1])) if localized else None,
                    lipsync=lipsync,provenance=provenance,gameplay_semantics_validated=False)
    finally: c.close()


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__); sub=p.add_subparsers(dest='command',required=True)
    b=sub.add_parser('build'); b.add_argument('run'); b.add_argument('output')
    q=sub.add_parser('show'); q.add_argument('database'); q.add_argument('id',type=int)
    args=p.parse_args(); print(json.dumps(build(args.run,args.output) if args.command=='build' else lookup(args.database,args.id),indent=2))

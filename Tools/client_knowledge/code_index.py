"""Link client strings to exact functions, recovered retries and resolved callers/callees."""
import argparse
import json
from pathlib import Path
import sqlite3


def stream_records(path):
    with path.open('rb') as stream:
        while True:
            offset=stream.tell()
            line=stream.readline()
            if not line:
                return
            yield offset,len(line),json.loads(line)


def build(run, output):
    run,output=Path(run),Path(output)
    if output.exists():
        raise FileExistsError('Preserve existing code index')
    database=sqlite3.connect(output)
    report=dict(native_functions=0,recovered_failures=0,remaining_failures=0,strings=0,calls=0)
    try:
        database.executescript('''
        CREATE TABLE functions(sha256 TEXT,address TEXT,name TEXT,status TEXT,
            export_path TEXT,byte_offset INTEGER,byte_length INTEGER,program TEXT,
            PRIMARY KEY(sha256,address));
        CREATE TABLE strings(sha256 TEXT,address TEXT,text TEXT,refs TEXT,
            PRIMARY KEY(sha256,address));
        CREATE TABLE calls(sha256 TEXT,source TEXT,target TEXT,source_name TEXT,target_name TEXT,
            PRIMARY KEY(sha256,source,target));
        CREATE INDEX call_targets ON calls(sha256,target);
        ''')
        for summary_path in sorted((run/'native').glob('*/summary.json')):
            summary=json.loads(summary_path.read_text())
            count=0
            for file in sorted(summary_path.parent.glob('functions-*.jsonl')):
                for offset,length,row in stream_records(file):
                    database.execute('INSERT INTO functions VALUES(?,?,?,?,?,?,?,?)',
                        (summary['sha256'],row['address'],row['name'],row['status'],str(file.resolve()),offset,length,summary['program']))
                    count+=1
            if count!=summary['functions_exported']:
                raise ValueError('Native export count mismatch')
            database.commit()
            print('INDEXED '+summary['program'],flush=True)
        for summary_path in sorted((run/'retry').glob('*/summary.json')) if (run/'retry').exists() else []:
            summary=json.loads(summary_path.read_text())
            count=0
            for offset,length,row in stream_records(summary_path.parent/'retry-functions.jsonl'):
                count+=1
                prior=database.execute('SELECT status FROM functions WHERE sha256=? AND address=?',
                    (summary['sha256'],row['address'])).fetchone()
                if not prior:
                    raise ValueError('Retry has no original function provenance')
                if row['status']=='DECOMPILED' and prior[0]=='FAILED':
                    database.execute('UPDATE functions SET name=?,status=?,export_path=?,byte_offset=?,byte_length=? WHERE sha256=? AND address=?',
                        (row['name'],row['status'],str((summary_path.parent/'retry-functions.jsonl').resolve()),offset,length,summary['sha256'],row['address']))
                    report['recovered_failures']+=1
            if count!=summary['attempted']:
                raise ValueError('Retry export count mismatch')
            database.commit()
        for summary_path in sorted((run/'references').glob('*/summary.json')) if (run/'references').exists() else []:
            summary=json.loads(summary_path.read_text())
            strings=calls=0
            for _,_,row in stream_records(summary_path.parent/'strings.jsonl'):
                database.execute('INSERT INTO strings VALUES(?,?,?,?)',
                    (summary['sha256'],row['address'],row['text'],json.dumps(row['references'])))
                strings+=1
            for _,_,row in stream_records(summary_path.parent/'calls.jsonl'):
                database.execute('INSERT INTO calls VALUES(?,?,?,?,?)',
                    (summary['sha256'],row['from'],row['to'],row['from_name'],row['to_name']))
                calls+=1
            if strings!=summary['defined_strings'] or calls!=summary['resolved_call_edges']:
                raise ValueError('Reference export count mismatch')
            database.commit()
            report['strings']+=strings
            report['calls']+=calls
        report['native_functions']=database.execute('SELECT count(*) FROM functions').fetchone()[0]
        report['remaining_failures']=database.execute("SELECT count(*) FROM functions WHERE status='FAILED'").fetchone()[0]
        output.with_suffix('.coverage.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
        return report
    finally:
        database.close()


def connect(database):
    return sqlite3.connect(f'{Path(database).resolve().as_uri()}?mode=ro',uri=True)


def lookup(database,text,sha256,limit=10):
    if not 1<=limit<=1000 or not text:
        raise ValueError('Nonempty query and limit 1..1000 required')
    connection=connect(database)
    try:
        return [dict(address=row[0],text=row[1],references=json.loads(row[2]),sha256=sha256)
                for row in connection.execute('SELECT address,text,refs FROM strings WHERE sha256=? AND instr(lower(text),lower(?))>0 LIMIT ?',
                    (sha256,text,limit))]
    finally:
        connection.close()


def function(database,sha256,address):
    connection=connect(database)
    try:
        row=connection.execute('SELECT export_path,byte_offset,byte_length,status,program FROM functions WHERE sha256=? AND address=?',
            (sha256,address)).fetchone()
        if row is None:
            raise KeyError('No exported function for this binary hash/address')
        with Path(row[0]).open('rb') as stream:
            stream.seek(row[1]);record=json.loads(stream.read(row[2]))
        if record['address']!=address or record['status']!=row[3]:
            raise ValueError('Export changed since index was built')
        calls=[dict(zip(('to','name'),item)) for item in connection.execute(
            'SELECT target,target_name FROM calls WHERE sha256=? AND source=?',(sha256,address))]
        callers=[dict(zip(('from','name'),item)) for item in connection.execute(
            'SELECT source,source_name FROM calls WHERE sha256=? AND target=?',(sha256,address))]
        return dict(sha256=sha256,program=row[4],record=record,export=row[0],calls=calls,callers=callers,
                    indirect_calls_may_be_unresolved=True,original_source_recovered=False)
    finally:
        connection.close()


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    sub=parser.add_subparsers(dest='command',required=True)
    build_args=sub.add_parser('build');build_args.add_argument('run');build_args.add_argument('output')
    strings=sub.add_parser('strings');strings.add_argument('database');strings.add_argument('sha256');strings.add_argument('query');strings.add_argument('--limit',type=int,default=10)
    functions=sub.add_parser('function');functions.add_argument('database');functions.add_argument('sha256');functions.add_argument('address')
    args=parser.parse_args()
    if args.command=='build':
        result=build(args.run,args.output)
    elif args.command=='strings':
        result=lookup(args.database,args.query,args.sha256,args.limit)
    else:
        result=function(args.database,args.sha256,args.address)
    print(json.dumps(result,indent=2))

"""Read SDB rows by hash-verified column names; never treat row ordinals as IDs."""
import argparse
import json
from pathlib import Path


def query(run, table_name, where=None, limit=20):
    if not 1 <= limit <= 1000:
        raise ValueError('limit must be 1..1000')
    run = Path(run)
    mapping = json.loads((run / 'sdb/hash-verified-column-names.json').read_text())
    table = next((row for row in mapping['tables'] if row['name'] == table_name), None)
    if table is None:
        raise KeyError('Unknown verified table alias')
    names = [column['name'] if column['verified_hash_match'] else f"column-{column['Id']}"
             for column in table['columns']]
    if len(set(names)) != len(names):
        raise ValueError('Ambiguous duplicate column names')
    filters = []
    for expression in where or []:
        name, value = expression.split('=', 1)
        if name not in names:
            raise KeyError(f'Unknown or unresolved column: {name}')
        filters.append((names.index(name), json.loads(value)))
    manifest = json.loads((run / 'sdb/manifest.json').read_text(encoding='utf-8-sig'))
    results = []
    with (run / 'sdb' / f"table-{table['table_id']}.jsonl").open(encoding='utf-8-sig') as stream:
        for line in stream:
            row = json.loads(line)
            if len(row['values']) != len(names):
                raise ValueError('Row/schema column count mismatch')
            if not all(row['values'][position] == value for position, value in filters):
                continue
            results.append(dict(table=table_name, table_id=table['table_id'], row_ordinal=row['index'],
                                sdb_sha256=manifest['sha256'], values=dict(zip(names,row['values'])),
                                gameplay_semantics_validated=False))
            if len(results) >= limit:
                break
    return results


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run')
    parser.add_argument('table')
    parser.add_argument('--where', action='append')
    parser.add_argument('--limit', type=int, default=20)
    args = parser.parse_args()
    print(json.dumps(query(args.run,args.table,args.where,args.limit),indent=2))

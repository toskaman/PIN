"""Build navigable table and embedded API documentation catalogs with exact provenance."""
import argparse
import collections
import json
from pathlib import Path
import re


def build(run, output):
    run, output = Path(run), Path(output)
    output.mkdir(parents=True, exist_ok=False)
    manifest = json.loads((run / 'sdb/manifest.json').read_text(encoding='utf-8-sig'))
    names = json.loads((run / 'sdb/verified-table-names.json').read_text(encoding='utf-8-sig'))
    tables = []
    for table in manifest['table_manifest']:
        schema = json.loads((run / 'sdb' / f"table-{table['Id']}.schema.json").read_text(encoding='utf-8-sig'))
        tables.append(dict(name=names[str(table['Id'])], table_id=table['Id'], rows=table['rows'],
                           columns=schema['Columns'], sha256=manifest['sha256'],
                           rows_file=f"../sdb/{table['file']}", semantic_columns_verified=False))
    (output / 'tables.json').write_text(json.dumps(tables, indent=2), encoding='utf-8')
    core = 'system/bin/FirefallClient.exe.pre_steam_patch'
    records = [json.loads(line) for line in (run / 'corpus-expanded/manifest.jsonl').read_text().splitlines()]
    fingerprint = next(record['sha256'] for record in records if record['source'] == core)
    api = []
    strings = run / 'corpus-expanded/pe' / (core + '.strings.tsv')
    with strings.open(encoding='utf-8') as stream:
        next(stream)
        for line in stream:
            parts = line.rstrip('\n').split('\t', 2)
            if len(parts) != 3:
                continue
            offset, encoding, content = parts
            if 'Usage:' not in content:
                continue
            names_found = re.findall(r'\b([A-Z][A-Za-z0-9_]*\.[A-Za-z0-9_]+)\s*\(', content)
            api.append(dict(source=core, sha256=fingerprint, file_offset=offset, encoding=encoding,
                            documentation=content, api_names=names_found,
                            evidence='EMBEDDED_USAGE_STRING', implementation_validated=False))
    (output / 'embedded-api.jsonl').write_text(''.join(json.dumps(row)+'\n' for row in api), encoding='utf-8')
    namespaces = collections.Counter(name.split('.')[0] for row in api for name in row['api_names'])
    lines = ['# Static client catalogs', '',
             'These entries retain source provenance. Embedded usage strings describe intended interfaces;',
             'they do not prove implementation behavior or server support.', '',
             f'Tables: {len(tables)}. Raw rows: {sum(table["rows"] for table in tables):,}.',
             f'Embedded usage strings: {len(api)}.', '', '## API namespaces', '',
             '| Namespace | Documented signatures found |', '| --- | --- |']
    lines.extend(f'| {name} | {count} |' for name, count in sorted(namespaces.items()))
    lines += ['', '## Static database tables', '', '| Table | ID | Rows |', '| --- | --- | --- |']
    lines.extend(f'| {table["name"]} | {table["table_id"]} | {table["rows"]} |'
                 for table in sorted(tables, key=lambda row: row['name']))
    (output / 'README.md').write_text('\n'.join(lines)+'\n', encoding='utf-8')
    return dict(tables=len(tables), rows=sum(table['rows'] for table in tables), embedded_usage_strings=len(api),
                namespaces=dict(namespaces))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run')
    parser.add_argument('output')
    args = parser.parse_args()
    print(json.dumps(build(args.run, args.output), indent=2))

"""Verify reconstructed property-name candidates against exact SDB column hashes."""
import argparse
import hashlib
import json
from pathlib import Path
import re


def ffhash(text):
    value = 2166136261
    for byte in text.encode('ascii'):
        value = (16777619 * (value ^ byte)) & 0xffffffff
    temporary = (8193 * value) & 0xffffffff
    value = (9 * (temporary ^ (temporary >> 7))) & 0xffffffff
    return (33 * (value ^ (value >> 17))) & 0xffffffff


def snake(name):
    name = re.sub(r'([A-Z]+)([A-Z][a-z])', r'\1_\2', name)
    return re.sub(r'([a-z0-9])([A-Z])', r'\1_\2', name).lower()


def resolve(run, records_root, output):
    run, records_root, output = Path(run), Path(records_root), Path(output)
    if output.exists():
        raise FileExistsError('Preserve prior semantic mapping')
    names = json.loads((run / 'sdb/verified-table-names.json').read_text(encoding='utf-8-sig'))
    for identifier, name in names.items():
        if ffhash(name) != int(identifier):
            raise ValueError('Hash implementation disagrees with verified table aliases')
    records = {}
    for path in records_root.rglob('*.cs'):
        data = path.read_bytes()
        text = data.decode('utf-8-sig')
        namespace = re.search(r'namespace\s+GameServer\.StaticDB\.Records\.([\w.]+)', text)
        classname = re.search(r'\b(?:record\s+class|class|record|struct)\s+(\w+)', text)
        if not namespace or not classname:
            continue
        alias = namespace[1].replace('.', '::') + '::' + classname[1]
        properties = re.findall(r'public\s+([\w.<>?\[\]]+)\s+(\w+)\s*\{\s*get\s*;', text)
        candidates = {}
        for position, (datatype, property_name) in enumerate(properties):
            candidate = snake(property_name)
            candidates.setdefault(ffhash(candidate), []).append(dict(name=candidate, property=property_name,
                                                                       inferred_cs_type=datatype, property_position=position))
        records[alias] = dict(source=str(path), sha256=hashlib.sha256(data).hexdigest(), candidates=candidates)
    tables = []
    matched = columns = 0
    for identifier, alias in names.items():
        schema = json.loads((run / 'sdb' / f'table-{identifier}.schema.json').read_text(encoding='utf-8-sig'))
        record = records.get(alias)
        mapped = []
        for position, column in enumerate(schema['Columns']):
            candidates = record['candidates'].get(column['Id'], []) if record else []
            unique = len(candidates) == 1
            mapped.append(dict(column, position=position, name=candidates[0]['name'] if unique else None,
                               candidates=candidates, verified_hash_match=unique,
                               property_order_matches=unique and candidates[0]['property_position'] == position,
                               gameplay_semantics_validated=False))
            matched += unique
            columns += 1
        tables.append(dict(table_id=int(identifier), name=alias,
                           candidate_source=record['source'] if record else None,
                           candidate_source_sha256=record['sha256'] if record else None,
                           columns=mapped))
    report = dict(hash_algorithm='FauFau.Util.Checksum.FFnv32; uint32 wrapping',
                  verified_table_aliases=len(names), columns=columns, hash_matched_columns=matched,
                  unresolved_columns=columns-matched, tables=tables, all_semantics_verified=False)
    output.write_text(json.dumps(report, indent=2), encoding='utf-8')
    return {key:report[key] for key in ('verified_table_aliases','columns','hash_matched_columns','unresolved_columns')}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run')
    parser.add_argument('records')
    parser.add_argument('output')
    args = parser.parse_args()
    print(json.dumps(resolve(args.run,args.records,args.output),indent=2))

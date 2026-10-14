"""Resolve inventory filenames/hashes to completed extraction evidence without implying gameplay validity."""
import argparse
import collections
import json
from pathlib import Path
import re
import sqlite3


def records(path):
    with path.open(encoding='utf-8') as stream:
        for line in stream:
            yield json.loads(line)


def build(run,output):
    run,output=Path(run),Path(output)
    if output.exists() or output.with_suffix('.coverage.json').exists():
        raise FileExistsError('Preserve prior asset catalog')
    database=sqlite3.connect(output);known={};aliases=collections.defaultdict(list);counts=collections.Counter()
    try:
        database.executescript('''
        CREATE TABLE assets(source TEXT PRIMARY KEY,sha256 TEXT,size INTEGER,filename TEXT,
                            suffix TEXT,numeric_filename_identifier INTEGER,inventory_status TEXT);
        CREATE INDEX assets_hash ON assets(sha256);
        CREATE INDEX assets_filename ON assets(filename COLLATE NOCASE);
        CREATE INDEX assets_numeric ON assets(numeric_filename_identifier);
        CREATE TABLE evidence(source TEXT,kind TEXT,path TEXT,metadata TEXT);
        CREATE INDEX evidence_source ON evidence(source);
        CREATE TABLE contained(container_source TEXT,kind TEXT,identifier TEXT,logical_name TEXT,
            filename TEXT,sha256 TEXT,payload_offset INTEGER,payload_bytes INTEGER,metadata_path TEXT,details TEXT);
        CREATE INDEX contained_id ON contained(identifier);
        CREATE INDEX contained_name ON contained(filename COLLATE NOCASE);
        CREATE INDEX contained_hash ON contained(sha256);
        ''')
        for row in records(run/'corpus-expanded/manifest.jsonl'):
            path=Path(row['source']);stem=path.stem
            identifier=int(stem) if stem.isascii() and stem.isdecimal() and len(stem)<=18 else None
            database.execute('INSERT INTO assets VALUES(?,?,?,?,?,?,?)',
                             (row['source'],row['sha256'],row['size'],path.name,path.suffix.lower(),identifier,row['status']))
            known[row['source']]=row['sha256'];aliases[row['sha256']].append(row['source'])
        missing=[]
        for folder,kind in [('assets-v1','SPATIAL_PREFIX'),('terrain-v2','TERRAIN_BLOCKS'),
                            ('mesh-v2','MESH_LAYOUT'),('opaque-assets-v1','OPAQUE_ASSET_INDEX'),
                            ('image-headers-v2','IMAGE_HEADER'),
                            ('supplementary-text-v1','SUPPLEMENTARY_TEXT_OR_ALIAS'),
                            ('font-media-cursor-v1','FONT_MEDIA_CURSOR_METADATA'),
                            ('resource-archives-v1','RESOURCE_ARCHIVE'),
                            ('texture-archives-v4','TEXTURE_ARCHIVE'),
                            ('shader-archives-v1','SHADER_ARCHIVE'),
                            ('virtual-geometry-v1','VIRTUAL_GEOMETRY'),
                            ('virtual-texture-tiles-v2','VIRTUAL_TEXTURE')]:
            manifest=run/folder/'manifest.jsonl'
            if not (run/folder/'summary.json').exists():missing.append(folder);continue
            for row in records(manifest):
                if known.get(row['source'])!=row['sha256']:
                    raise ValueError('Asset evidence hash/source differs from inventory')
                database.execute('INSERT INTO evidence VALUES(?,?,?,?)',
                                 (row['source'],kind,str(manifest.resolve()),json.dumps(row)))
                counts[kind]+=1
                if kind in ('RESOURCE_ARCHIVE','TEXTURE_ARCHIVE','SHADER_ARCHIVE','VIRTUAL_GEOMETRY'):
                    metadata_path=(run/folder/row['metadata_file']).resolve(strict=True)
                    if not metadata_path.is_relative_to((run/folder).resolve()):
                        raise ValueError('Container metadata escaped extraction directory')
                    container=json.loads(metadata_path.read_text(encoding='utf-8'))
                    entries=container.get('entries',container.get('shaders',[]))
                    if kind=='VIRTUAL_GEOMETRY' and row['source'].endswith('.vgeo'):
                        entries=[p for p in container['pages'] if p['record_count']]
                    for entry in entries:
                        if 'dialog_identifier' in entry:
                            contained_kind='LIPSYNC_DIALOG';identifier=str(entry['dialog_identifier']);name=None
                            sha=entry['sha256'];offset=entry['offset'];size=entry['size']
                        elif 'resource_id' in entry:
                            contained_kind='INSPECTOR_RESOURCE';identifier=str(entry['resource_id']);name=entry.get('logical_name')
                            sha=entry['sha256'];offset=entry['offset'];size=entry['size']
                        elif 'record_count' in entry:
                            contained_kind='VIRTUAL_GEOMETRY_PAGE';identifier=str(entry['index']);name='page/'+identifier
                            sha=entry['packed_sha256'];offset=entry['payload_offset'];size=entry['packed_bytes']
                        elif 'source_name' in entry:
                            contained_kind='LOW_MIP_TEXTURE';name=entry['source_name'].replace('\\','/')
                            identifier=Path(name).name;sha=entry['packed_sha256'];offset=entry['payload_offset'];size=entry['packed_bytes']
                        else:
                            contained_kind='SHADER_BYTECODE';identifier=entry['key_hex'];name=entry['stage']+'/'+identifier
                            sha=entry['sha256'];offset=entry['bytecode_offset'];size=entry['bytecode_size']
                        if not 0<=offset<=offset+size<=row['size'] or not re.fullmatch('[a-f0-9]{64}',sha):
                            raise ValueError('Invalid contained resource hash/bounds')
                        database.execute('INSERT INTO contained VALUES(?,?,?,?,?,?,?,?,?,?)',
                            (row['source'],contained_kind,identifier,name,Path(name).name if name else None,
                             sha,offset,size,str(metadata_path),json.dumps(entry)))
                        counts['CONTAINED_'+contained_kind]+=1
        tiles_manifest=run/'virtual-texture-tiles-v2/tiles.jsonl'
        if (run/'virtual-texture-tiles-v2/summary.json').exists():
            for entry in records(tiles_manifest):
                source=entry['source'];sha=entry['packed_sha256'];offset=entry['offset'];size=entry['packed_bytes']
                if known.get(source)!=entry['source_sha256'] or not re.fullmatch('[a-f0-9]{64}',sha):
                    raise ValueError('Virtual texture contained source/hash mismatch')
                source_size=database.execute('SELECT size FROM assets WHERE source=?',(source,)).fetchone()[0]
                if not 0<=offset<=offset+size<=source_size:raise ValueError('Virtual texture contained bounds mismatch')
                name='mip/'+str(entry['mip'])+'/tile/'+str(entry['tile'])
                database.execute('INSERT INTO contained VALUES(?,?,?,?,?,?,?,?,?,?)',
                    (source,'VIRTUAL_TEXTURE_TILE',str(entry['tile']),name,None,sha,offset,size,str(tiles_manifest.resolve()),json.dumps(entry)))
                counts['CONTAINED_VIRTUAL_TEXTURE_TILE']+=1
        for summary_path in sorted((run/'native').glob('*/summary.json')):
            row=json.loads(summary_path.read_text());sha=row['sha256']
            if sha not in aliases:raise ValueError('Native summary has no inventory hash')
            for source in aliases[sha]:
                database.execute('INSERT INTO evidence VALUES(?,?,?,?)',
                                 (source,'NATIVE_PROGRAM',str(summary_path.resolve()),json.dumps(row)))
                counts['NATIVE_PROGRAM']+=1
        for source,sha in known.items():
            managed=run/'managed'/source.replace('/','_')
            if managed.is_dir():
                database.execute('INSERT INTO evidence VALUES(?,?,?,?)',
                                 (source,'MANAGED_SOURCES',str(managed.resolve()),json.dumps(dict(sha256=sha,original_source_recovered=False))))
                counts['MANAGED_SOURCES']+=1
        database.commit()
        integrity=database.execute('PRAGMA integrity_check').fetchall()
        if integrity!=[('ok',)]:raise ValueError('Asset catalog integrity failed')
        report=dict(inventory_paths=len(known),evidence_counts=dict(counts),incomplete_asset_folders=missing,
                    sqlite_integrity=integrity,all_game_information_recovered=False,
                    numeric_filename_identifier_is_not_semantic_asset_id=True)
        output.with_suffix('.coverage.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
        return report
    finally:database.close()


def lookup(database,query,limit=20):
    if not query or not 1<=limit<=1000:raise ValueError('Nonempty query and limit 1..1000 required')
    connection=sqlite3.connect(f'{Path(database).resolve().as_uri()}?mode=ro',uri=True)
    connection.row_factory=sqlite3.Row
    try:
        if re.fullmatch('[a-fA-F0-9]{64}',query):where='sha256=?';value=query.lower()
        elif query.isascii() and query.isdecimal() and len(query)<=18:
            where='numeric_filename_identifier=?';value=int(query)
        elif '/' in query or '\\' in query:where='source=? COLLATE NOCASE';value=query.replace('\\','/')
        else:where='filename=? COLLATE NOCASE';value=query
        result=[]
        for row in connection.execute('SELECT * FROM assets WHERE '+where+' ORDER BY source LIMIT ?',(value,limit)):
            item=dict(row);item['evidence']=[]
            for evidence in connection.execute('SELECT kind,path,metadata FROM evidence WHERE source=?',(row['source'],)):
                metadata=json.loads(evidence['metadata'])
                truncated=len(evidence['metadata'])>32000
                if truncated:
                    metadata={key:value for key,value in metadata.items() if not isinstance(value,(list,dict))}
                item['evidence'].append(dict(kind=evidence['kind'],path=evidence['path'],metadata=metadata,
                                             metadata_abbreviated=truncated))
            result.append(item)
        return result
    finally:connection.close()


def contained(database,query,limit=20):
    if not query or not 1<=limit<=1000:raise ValueError('Nonempty query and limit 1..1000 required')
    connection=sqlite3.connect(f'{Path(database).resolve().as_uri()}?mode=ro',uri=True)
    connection.row_factory=sqlite3.Row
    try:
        if re.fullmatch('[a-fA-F0-9]{64}',query):
            where='sha256=?';values=[query.lower()]
        else:
            where='identifier=? OR logical_name=? COLLATE NOCASE OR filename=? COLLATE NOCASE'
            normalized=query.replace('\\','/');values=[query,normalized,normalized]
        result=[]
        for row in connection.execute('SELECT * FROM contained WHERE '+where+' ORDER BY container_source,kind LIMIT ?',[*values,limit]):
            item=dict(row);item['details']=json.loads(item['details']);result.append(item)
        return result
    finally:connection.close()


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);commands=parser.add_subparsers(dest='command',required=True)
    build_args=commands.add_parser('build');build_args.add_argument('run');build_args.add_argument('output')
    query_args=commands.add_parser('show');query_args.add_argument('database');query_args.add_argument('query')
    query_args.add_argument('--limit',type=int,default=20)
    contained_args=commands.add_parser('contained');contained_args.add_argument('database');contained_args.add_argument('query')
    contained_args.add_argument('--limit',type=int,default=20);args=parser.parse_args()
    result=build(args.run,args.output) if args.command=='build' else (contained if args.command=='contained' else lookup)(args.database,args.query,args.limit)
    print(json.dumps(result,indent=2))

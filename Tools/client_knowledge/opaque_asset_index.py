"""Index binary string evidence and bounded zone node candidates without guessing semantics."""
import argparse
import collections
import hashlib
import json
from pathlib import Path
import re
import sqlite3
import struct

try:
    from .asset_containers import zone
except ImportError:
    from asset_containers import zone


MARKER=struct.pack('<Q',0x12ed5a12ed5b12ed)
SUFFIXES={'.zone','.worlddir','.hkx','.anmd','.anet','.pose','.barf','.czi','.czip','.shdnet','.bnk','.wem'}


def strings(data,minimum=8):
    if not 4<=minimum<=256:
        raise ValueError('String minimum must be 4..256')
    result=[]
    for encoding,pattern in [('ASCII',rb'[ -~]{%d,}'%minimum),
                             ('UTF16LE_ASCII',rb'(?:[ -~]\x00){%d,}'%minimum)]:
        for match in re.finditer(pattern,data):
            result.append(dict(offset=match.start(),byte_length=len(match[0]),encoding=encoding,
                               text=match[0].decode('ascii' if encoding=='ASCII' else 'utf-16le')))
    return result


def zone_nodes(data):
    header=zone(data);start=header['header_bytes']
    if data[start:start+8]!=MARKER or len(data)<start+16:
        raise ValueError('Missing zone root node')
    identifier,length=struct.unpack_from('<II',data,start+8)
    if identifier!=0x30000 or start+16+length!=len(data):
        raise ValueError('Zone root length/id mismatch')
    nodes=[];rejected=[];stack=[];position=start;conflicts=0
    while (position:=data.find(MARKER,position))>=0:
        if position+16>len(data):
            rejected.append(dict(offset=position,reason='truncated_candidate_header'));break
        identifier,length=struct.unpack_from('<II',data,position+8)
        end=position+16+length
        if end>len(data):
            rejected.append(dict(offset=position,reason='candidate_exceeds_root',node_id=identifier,payload_bytes=length))
            position+=8;continue
        while stack and position>=nodes[stack[-1]]['end_offset']:
            stack.pop()
        if stack and (position<nodes[stack[-1]]['payload_offset'] or end>nodes[stack[-1]]['end_offset']):
            conflicts+=1
            rejected.append(dict(offset=position,reason='candidate_interval_conflict',node_id=identifier,payload_bytes=length))
            position+=8;continue
        parent=stack[-1] if stack else None
        payload_offset=position+16
        nodes.append(dict(index=len(nodes),offset=position,node_id=identifier,payload_offset=payload_offset,
                          payload_bytes=length,end_offset=end,parent_candidate=parent,
                          payload_sha256=hashlib.sha256(memoryview(data)[payload_offset:end]).hexdigest(),
                          child_candidates=[],unclassified_ranges=[]))
        if parent is not None:nodes[parent]['child_candidates'].append(len(nodes)-1)
        stack.append(len(nodes)-1);position+=8
    for node in nodes:
        cursor=node['payload_offset']
        for child_index in node['child_candidates']:
            child=nodes[child_index]
            if child['offset']>cursor:
                node['unclassified_ranges'].append(dict(offset=cursor,length=child['offset']-cursor))
            cursor=child['end_offset']
        if cursor<node['end_offset']:
            node['unclassified_ranges'].append(dict(offset=cursor,length=node['end_offset']-cursor))
    return dict(header=header,nodes=nodes,rejected_candidates=rejected,candidate_interval_conflicts=conflicts,
                payload_semantics_decoded=False,
                structure_provenance='Observed exact node marker, uint32 id/length and bounded interval containment; candidate hierarchy')


def build(run,output):
    run,output=Path(run),Path(output);output.mkdir(parents=True,exist_ok=False)
    root=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    database=sqlite3.connect(output/'search.sqlite')
    database.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED,sha256 UNINDEXED,kind UNINDEXED,content)')
    counts=collections.Counter();extensions=collections.Counter();unique={};string_count=0;node_count=0;rejected_count=0
    try:
        with (run/'corpus-expanded/manifest.jsonl').open(encoding='utf-8') as source, (output/'manifest.jsonl').open('x',encoding='utf-8') as dest:
            for line in source:
                record=json.loads(line);suffix=Path(record['source']).suffix.lower()
                if not record['source'].startswith('system/') or suffix not in SUFFIXES:continue
                row={key:record[key] for key in ('source','sha256','size')}
                try:
                    sha=record['sha256']
                    if sha not in unique:
                        data=(root/record['source']).read_bytes()
                        if hashlib.sha256(data).hexdigest()!=sha:raise ValueError('Source changed since inventory')
                        matches=strings(data) if suffix!='.wem' else []
                        string_count+=len(matches)
                        path=sha+'.strings.jsonl'
                        with (output/path).open('x',encoding='utf-8') as strings_output:
                            for match in matches:strings_output.write(json.dumps(match)+'\n')
                        metadata=dict(status='BINARY_STRINGS_AND_HEADER_ONLY',magic_hex=data[:32].hex(),
                                      strings_file=path,string_matches=len(matches),
                                      strings_scope='Printable ASCII and ASCII-character UTF16LE, minimum8 bytes/chars; binary matches may be coincidental',
                                      payload_semantics_decoded=False,strings_scan_omitted=suffix=='.wem')
                        if suffix=='.zone':
                            try:
                                report=zone_nodes(data);path=sha+'.zone-nodes.json'
                                (output/path).write_text(json.dumps(report,separators=(',',':')),encoding='utf-8')
                                node_count+=len(report['nodes']);rejected_count+=len(report['rejected_candidates'])
                                metadata.update(status='ZONE_NODE_CANDIDATES_AND_STRINGS',nodes_file=path,
                                                nodes=len(report['nodes']),rejected_candidates=len(report['rejected_candidates']))
                            except ValueError as error:
                                metadata['node_decode_error']=str(error)
                        unique[sha]=metadata
                    row.update(unique[sha])
                    database.execute('INSERT INTO documents VALUES(?,?,?,?)',
                                     (record['source'],sha,'OPAQUE_ASSET_METADATA',json.dumps(row)))
                    with (output/row['strings_file']).open(encoding='utf-8') as matches_source:
                        matches_text='\n'.join(line.rstrip() for line in matches_source)
                    if matches_text:database.execute('INSERT INTO documents VALUES(?,?,?,?)',
                                                     (record['source'],sha,'BINARY_STRING_MATCHES',matches_text))
                except (ValueError,OSError,UnicodeError,struct.error) as error:
                    row.update(status='NOT_INDEXED',error=str(error))
                counts[row['status']]+=1;extensions[suffix]+=1;dest.write(json.dumps(row)+'\n')
                if sum(counts.values())%100==0:database.commit()
        database.commit()
        integrity=database.execute('PRAGMA integrity_check').fetchall()
        if integrity!=[('ok',)]:raise ValueError('Asset index integrity check failed')
        summary=dict(files=sum(counts.values()),statuses=dict(counts),extensions=dict(extensions),
                     unique_source_hashes=len(unique),unique_string_matches=string_count,
                     unique_zone_node_candidates=node_count,rejected_zone_candidates=rejected_count,
                     sqlite_integrity=integrity,all_game_information_recovered=False,
                     animation_semantics_decoded=False,audio_decoded=False,collision_geometry_verified=False)
        (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
        return summary
    finally:database.close()


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('run');parser.add_argument('output')
    args=parser.parse_args();print(json.dumps(build(args.run,args.output),indent=2))

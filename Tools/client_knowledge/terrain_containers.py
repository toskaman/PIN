"""Validate GtChunk v8 structure and recover zlib/LZMA blocks with provenance."""
import argparse
import collections
import hashlib
import json
import lzma
import math
from pathlib import Path
import struct
import zlib

MARKER=0x12ed5a12ed5b12ed


def gtchunk(data,max_output=512*1024*1024):
    offset=0

    def read(fmt):
        nonlocal offset
        size=struct.calcsize(fmt)
        if offset+size>len(data):raise ValueError('Truncated terrain structure')
        result=struct.unpack_from(fmt,data,offset);offset+=size
        return result

    def node():
        marker,identifier,length=read('<QIi')
        if marker!=MARKER or length<0:raise ValueError('Invalid node marker/length')
        return identifier,length

    _,root_length=node()
    version,timestamp,lods=read('<IQI')
    if version!=8 or not 1<=lods<=16:raise ValueError('Unsupported terrain version/LOD count')
    records=[]
    for lod in range(lods):
        start=offset
        _,length=node()
        index,exponent,unknown,compressed,raw=read('<IIIII')
        if exponent>8 or raw>max_output or compressed<4:raise ValueError('Invalid LOD sizes')
        subchunks=[]
        for sub in range(1<<(2*exponent)):
            _,sub_length=node()
            if sub_length!=36:raise ValueError('Unsupported subchunk node shape')
            unknown_sub,comp_sub,raw_sub=read('<III')
            bounds=read('<6f')
            if comp_sub<9 or raw_sub>max_output or not all(math.isfinite(value) for value in bounds):
                raise ValueError('Invalid terrain subchunk sizes/bounds')
            subchunks.append(dict(index=sub,compressed_bytes=comp_sub,decoded_bytes=raw_sub,
                bounds_first=bounds[:3],bounds_second=bounds[3:],unknown=unknown_sub))
        if offset!=start+16+length:raise ValueError('LOD node boundary mismatch')
        records.append(dict(index=index,compressed_bytes=compressed,decoded_bytes=raw,unknown=unknown,subchunks=subchunks))
    if offset!=16+root_length:raise ValueError('Root node boundary mismatch')
    payloads=[]

    def block(size,magic):
        nonlocal offset
        start=offset
        if size<4 or offset+size>len(data) or data[offset:offset+4]!=magic:
            raise ValueError('Compressed block marker/length mismatch')
        offset+=size
        return start,data[start+4:offset]

    for position,record in enumerate(records):
        record['data_file_offset'],compressed=block(record['compressed_bytes'],b'DATA')
        decoder=zlib.decompressobj()
        try:payload=decoder.decompress(compressed,record['decoded_bytes']+1)
        except zlib.error as error:raise ValueError('Bad LOD stream/checksum') from error
        if len(payload)!=record['decoded_bytes'] or not decoder.eof or decoder.unused_data or decoder.unconsumed_tail:
            raise ValueError('LOD decoded size/stream boundary mismatch')
        payloads.append((f'lod-{position}',payload))
        record['payload_sha256']=hashlib.sha256(payload).hexdigest()
        for sub in record['subchunks']:
            sub['data_file_offset'],compressed=block(sub['compressed_bytes'],b'DAT2')
            if len(compressed)<5:raise ValueError('Truncated LZMA properties')
            prop=compressed[0]
            lc=prop%9;lp=(prop//9)%5;pb=prop//45
            dictionary=struct.unpack_from('<I',compressed,1)[0]
            if prop>=225 or lc+lp>4 or dictionary>max_output:
                raise ValueError('Unsupported LZMA properties/dictionary size')
            try:
                decoder=lzma.LZMADecompressor(format=lzma.FORMAT_RAW,
                    filters=[dict(id=lzma.FILTER_LZMA1,dict_size=max(4096,dictionary),lc=lc,lp=lp,pb=pb)])
                recovery_limit=min(max_output,sub['decoded_bytes']+4096)
                payload=decoder.decompress(compressed[5:],max_length=recovery_limit+1)
            except (lzma.LZMAError,EOFError) as error:raise ValueError('Bad terrain LZMA stream') from error
            if len(payload)>recovery_limit or decoder.unused_data or (not decoder.eof and not decoder.needs_input):
                raise ValueError('Subchunk output limit/stream boundary mismatch')
            sub['decoded_actual_bytes']=len(payload)
            sub['decoded_size_matches_header']=len(payload)==sub['decoded_bytes']
            sub['lzma_end_marker_present']=decoder.eof
            sub['payload_sha256']=hashlib.sha256(payload).hexdigest()
            payloads.append((f'lod-{position}-sub-{sub["index"]}',payload))
    if offset!=len(data):raise ValueError('Unparsed terrain tail')
    return dict(version=version,timestamp_raw=timestamp,lods=lods,records=records,
                payload_semantics_decoded=False,collision_geometry_verified=False),payloads


def build(run,output):
    run,output=Path(run),Path(output)
    output.mkdir(parents=True,exist_ok=False)
    root=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    counts=collections.Counter();blocks=decoded=0
    with (output/'manifest.jsonl').open('x',encoding='utf-8') as dest:
        for line in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines():
            record=json.loads(line)
            if not record['source'].startswith('system/') or not record['source'].lower().endswith('.gtchunk'):continue
            result=dict(source=record['source'],sha256=record['sha256'])
            try:
                data=(root/record['source']).read_bytes()
                if hashlib.sha256(data).hexdigest()!=record['sha256']:raise ValueError('Source changed since inventory')
                metadata,payloads=gtchunk(data)
                folder=output/record['sha256'];folder.mkdir(exist_ok=True)
                for name,payload in payloads:
                    path=folder/(name+'.decoded.bin')
                    if path.exists():
                        if path.read_bytes()!=payload:raise ValueError('Duplicate hash output mismatch')
                    else:path.write_bytes(payload)
                    blocks+=1;decoded+=len(payload)
                result.update(metadata,status='BLOCKS_DECOMPRESSED_SEMANTICS_PARTIAL',payload_folder=str(folder.relative_to(output)))
            except (ValueError,OSError) as error:
                result.update(status='NOT_DECODED',error=str(error))
            dest.write(json.dumps(result,allow_nan=False)+'\n');dest.flush()
            counts[result['status']]+=1
            if sum(counts.values())%10==0:print('TERRAIN '+str(sum(counts.values())),flush=True)
    summary=dict(statuses=dict(counts),files=sum(counts.values()),decoded_blocks=blocks,
                 decoded_bytes=decoded,fully_decoded=False,parser_provenance='FauFau 1.5.4 GtChunkV8 inspected')
    (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
    return summary


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run');parser.add_argument('output')
    args=parser.parse_args()
    print(json.dumps(build(args.run,args.output),indent=2))

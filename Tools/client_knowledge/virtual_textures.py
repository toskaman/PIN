"""Bounded virtual texture v1 index recovery; no inferred texture semantics."""
import argparse
import hashlib
import json
from pathlib import Path
import struct


def fastlz2(data, max_bytes):
    if not data or (data[0]>>5)+1 != 2 or not 0<max_bytes<=16*1024*1024:
        raise ValueError('Unsupported FastLZ level or output limit')
    cursor=1;control=data[0]&31;output=bytearray()
    def read():
        nonlocal cursor
        if cursor>=len(data):raise ValueError('Truncated FastLZ stream')
        value=data[cursor];cursor+=1;return value
    while True:
        if control<32:
            count=control+1
            if cursor+count>len(data) or len(output)+count>max_bytes:raise ValueError('FastLZ literal exceeds input/output bound')
            output.extend(data[cursor:cursor+count]);cursor+=count
        else:
            count=(control>>5)-1;offset=(control&31)<<8
            if count==6:
                while True:
                    extension=read();count+=extension
                    if extension!=255:break
            low=read();distance=offset+low+1
            if low==255 and offset==(31<<8):distance=(read()<<8)+read()+8192
            count+=3
            if distance>len(output) or len(output)+count>max_bytes:raise ValueError('FastLZ reference exceeds history/output bound')
            # Copy the preceding period repeatedly, preserving overlapping LZ matches.
            period=bytes(output[-distance:])
            output.extend((period*((count+distance-1)//distance))[:count])
        if cursor==len(data):break
        control=read()
    return bytes(output)


def index_blocks(data):
    if len(data)<8:raise ValueError('Truncated virtual texture header')
    version,count=struct.unpack_from('<II',data)
    if version!=1 or count>(len(data)-8)//76:raise ValueError('Unsupported version or invalid header count')
    headers=[dict(index=i,offset=8+i*76,raw_words=list(struct.unpack_from('<19I',data,8+i*76))) for i in range(count)]
    cursor=8+count*76;blocks=[]
    for mip in range(7):
        if cursor+4>len(data):raise ValueError('Truncated virtual texture block length')
        size=struct.unpack_from('<I',data,cursor)[0];cursor+=4
        if not size or cursor+size>len(data):raise ValueError('Virtual texture block exceeds input bound')
        blocks.append(dict(mip=mip,offset=cursor,packed_bytes=size));cursor+=size
    if cursor!=len(data):raise ValueError('Virtual texture index trailing bytes')
    return headers,blocks


def build(run, output):
    run,output=Path(run),Path(output);output.mkdir(parents=True,exist_ok=False)
    source=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    name='system/vt/static.vtex_idx'
    inventory={r['source']:r for r in (json.loads(l) for l in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines())}
    raw=(source/name).read_bytes();sha=hashlib.sha256(raw).hexdigest()
    if sha!=inventory[name]['sha256']:raise ValueError('Virtual texture index changed since inventory')
    headers,blocks=index_blocks(raw)
    counts=[]
    for block in blocks:
        packed=raw[block['offset']:block['offset']+block['packed_bytes']]
        expected=(1024>>block['mip'])**2*16
        decoded=fastlz2(packed,expected)
        if len(decoded)!=expected:raise ValueError('Virtual texture map decoded size mismatch')
        filename='mip-'+str(block['mip'])+'-records.bin';(output/filename).write_bytes(decoded)
        records=[];sentinels=0
        for i,(offset,crc,size) in enumerate(struct.iter_unpack('<QII',decoded)):
            if (offset,crc,size)==(0xffffffffffffffff,0xffffffff,0xffffffff):
                sentinels+=1;continue
            if offset==0xffffffffffffffff or not size:raise ValueError('Unexpected partial sentinel or empty tile')
            records.append(dict(tile=i,offset=offset,crc32_hex=f'{crc:08x}',packed_bytes=size))
        block.update(decoded_file=filename,decoded_bytes=len(decoded),sha256=hashlib.sha256(decoded).hexdigest(),
                     packed_sha256=hashlib.sha256(packed).hexdigest(),nonempty_records=records,
                     total_records=expected//16,sentinel_records=sentinels,field_meanings_verified=False)
        counts.append(dict(mip=block['mip'],total_records=expected//16,nonempty_records=len(records),sentinel_records=sentinels))
        print('VIRTUAL TEXTURE INDEX '+json.dumps(counts[-1]),flush=True)
    report=dict(version=1,source=name,sha256=sha,size=len(raw),raw_texture_headers=headers,blocks=blocks,
                native_reader='0129e560',native_fastlz2='01709cd0',native_missing_decompiled_loop='0129e909..0129e934',
                primary_compression_source='https://raw.githubusercontent.com/ariya/FastLZ/master/fastlz.c',
                field_meanings_verified=False,tiles_decoded=False)
    (output/'metadata.json').write_text(json.dumps(report,separators=(',',':')),encoding='utf-8')
    summary=dict(raw_texture_headers=len(headers),blocks=counts,decoded_bytes=sum(b['decoded_bytes'] for b in blocks),
                 all_game_information_recovered=False,tiles_decoded=False)
    (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
    return summary


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('run');p.add_argument('output');args=p.parse_args()
    print(json.dumps(build(args.run,args.output),indent=2))

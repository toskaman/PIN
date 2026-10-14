"""Recover indexed installed virtual texture tiles, preserving unreferenced byte intervals."""
import argparse
import collections
import ctypes
import hashlib
import json
import lzma
from pathlib import Path
import sqlite3
import struct
import zlib


def sha(data):return hashlib.sha256(data).hexdigest()


class SizedLzmaSDK:
    def __init__(self,path):
        self.path=Path(path).resolve(strict=True);self.sha256=sha(self.path.read_bytes())
        self.library=ctypes.CDLL(str(self.path));self.function=self.library.recover_lzma
        self.function.argtypes=[ctypes.c_void_p,ctypes.c_size_t,ctypes.c_void_p,ctypes.POINTER(ctypes.c_size_t),
                                ctypes.c_void_p,ctypes.POINTER(ctypes.c_size_t),ctypes.POINTER(ctypes.c_int)]
        self.function.restype=ctypes.c_int

    def __call__(self,data,prop,dictionary,expected):
        if not data or len(data)>256*1024 or not 0<expected<=49152 or not 0<=prop<225 or not 4096<=dictionary<=1024*1024:
            raise ValueError('SDK input/properties/output outside bound')
        raw=ctypes.create_string_buffer(data);out=ctypes.create_string_buffer(expected)
        props=ctypes.create_string_buffer(bytes([prop])+struct.pack('<I',dictionary))
        length=ctypes.c_size_t(expected);used=ctypes.c_size_t(0);status=ctypes.c_int(0)
        code=self.function(raw,len(data),out,ctypes.byref(length),props,ctypes.byref(used),ctypes.byref(status))
        if code!=0 or length.value!=expected or not 0<used.value<=len(data):
            raise ValueError('SDK sized LZMA decode failed: '+str((code,length.value,used.value,status.value)))
        return out.raw,used.value


def sized_segment(data,prop,dictionary,expected):
    if prop>=225 or prop%9+(prop//9)%5>4 or not 4096<=dictionary<=1024*1024:
        raise ValueError('Invalid LZMA properties/dictionary bound')
    filter=dict(id=lzma.FILTER_LZMA1,dict_size=dictionary,lc=prop%9,lp=(prop//9)%5,pb=prop//45)
    def decode(prefix):
        decoder=lzma.LZMADecompressor(format=lzma.FORMAT_RAW,filters=[filter])
        return decoder.decompress(data[:prefix],max_length=expected)
    # Native sized LZMA segments lack an end marker. Find the shortest complete
    # prefix that produces the exact declared output, without eating the next segment.
    low=0;high=len(data)
    while low<high:
        middle=(low+high)//2
        try:full=len(decode(middle))==expected
        except lzma.LZMAError:full=True
        if full:high=middle
        else:low=middle+1
    try:out=decode(high)
    except lzma.LZMAError as error:raise ValueError('Corrupt sized LZMA segment') from error
    if len(out)!=expected:raise ValueError('Truncated sized LZMA segment')
    return out,high


def decode_tile(packed,crc,segment_decoder=None):
    if not 9<=len(packed)<=256*1024:raise ValueError('Tile packed size exceeds bound')
    declared=struct.unpack_from('<I',packed,5)[0]&0xffffff
    kind=packed[8]
    if declared!=0xc000:raise ValueError('Unsupported tile declared size')
    consumed=[];cursor=9
    # The Python prefix-search reader is a synthetic-test helper. Actual extraction
    # requires the SDK's exact consumed-input result for concatenated sized streams.
    segment_decoder=segment_decoder or sized_segment
    if kind==13:
        if len(packed)<9+declared:raise ValueError('Truncated raw tile')
        intermediate=packed[9:9+declared];cursor+=declared;decoded=intermediate
    elif kind==1:
        dictionary=struct.unpack_from('<I',packed,1)[0]
        intermediate,size=segment_decoder(packed[9:],packed[0],dictionary,declared)
        consumed.append(size);cursor+=size;decoded=intermediate
    elif kind==16:
        if len(packed)<12:raise ValueError('Truncated planar tile header')
        dictionary=struct.unpack_from('<I',packed,1)[0];cursor=12;parts=[]
        for prop,size in zip(packed[9:12],(0x3000,0x4800,0x4800)):
            part,length=segment_decoder(packed[cursor:],prop,dictionary,size)
            parts.append(part);consumed.append(length);cursor+=length
        intermediate=b''.join(parts);planes=[bytearray(0x4000) for _ in range(3)]
        for i in range(1024):
            for layer in range(3):
                base=16*i
                planes[layer][base:base+2]=intermediate[0xa800+layer*0x800+i*2:0xa800+layer*0x800+i*2+2]
                planes[layer][base+2:base+8]=intermediate[0x3000+layer*0x1800+i*6:0x3000+layer*0x1800+i*6+6]
                planes[layer][base+8:base+12]=intermediate[0x7800+layer*0x1000+i*4:0x7800+layer*0x1000+i*4+4]
                planes[layer][base+12:base+16]=intermediate[layer*0x1000+i*4:layer*0x1000+i*4+4]
        decoded=b''.join(planes)
    else:raise ValueError('Unsupported native tile compression kind: '+str(kind))
    actual=zlib.crc32(decoded[:0x4000])^zlib.crc32(decoded[0x4000:0x8000])^zlib.crc32(decoded[0x8000:])
    if actual!=crc:raise ValueError('Native tile three-plane CRC mismatch')
    return decoded,intermediate,dict(compression_kind=kind,declared_bytes=declared,segment_consumed_bytes=consumed,
                                   trailing_bytes_hex=packed[cursor:].hex(),trailing_meaning_verified=False,
                                   native_crc_verified=True,texture_channel_semantics_verified=False)


def build(run,output,lzma_sdk):
    decoder=SizedLzmaSDK(lzma_sdk)
    run,output=Path(run),Path(output);output.mkdir(parents=True,exist_ok=False)
    for folder in ('packed','decoded','intermediate'):(output/folder).mkdir()
    source=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    metadata=json.loads((run/'virtual-texture-index-v2/metadata.json').read_text())
    inventory={r['source']:r for r in (json.loads(l) for l in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines())}
    counts=collections.Counter();files=[];failures=[]
    db=sqlite3.connect(output/'search.sqlite')
    db.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED,sha256 UNINDEXED,kind UNINDEXED,content)')
    manifests=[]
    try:
        with (output/'tiles.jsonl').open('x',encoding='utf-8') as dest:
            for block in metadata['blocks']:
                mip=block['mip'];name='system/vt/static.vtex'+str(mip)
                if name not in inventory:
                    files.append(dict(source=name,status='NOT_INSTALLED',indexed_valid_tiles=len(block['nonempty_records'])))
                    continue
                item=inventory[name]
                with (source/name).open('rb') as stream:
                    if hashlib.file_digest(stream,'sha256').hexdigest()!=item['sha256']:raise ValueError('Virtual texture source changed since inventory')
                intervals=sorted((r['offset'],r['offset']+r['packed_bytes']) for r in block['nonempty_records'])
                end=0;gaps=[]
                for start,stop in intervals:
                    if start<end or stop>item['size']:raise ValueError('Tile overlap or source bound violation')
                    if start>end:gaps.append(dict(offset=end,bytes=start-end))
                    end=stop
                if end<item['size']:gaps.append(dict(offset=end,bytes=item['size']-end))
                file_report=dict(source=name,sha256=item['sha256'],size=item['size'],indexed_valid_tiles=len(intervals),
                                 indexed_payload_bytes=sum(stop-start for start,stop in intervals),
                                 unreferenced_bytes=sum(g['bytes'] for g in gaps),unreferenced_intervals=gaps,
                                 unreferenced_bytes_decoded=False)
                with (source/name).open('rb') as stream:
                    for record in block['nonempty_records']:
                        row=dict(source=name,source_sha256=item['sha256'],mip=mip,**record)
                        stream.seek(record['offset']);packed=stream.read(record['packed_bytes'])
                        if len(packed)!=record['packed_bytes']:raise ValueError('Short tile read')
                        row['packed_sha256']=sha(packed);row['packed_file']='packed/'+row['packed_sha256']+'.bin'
                        path=output/row['packed_file']
                        if not path.exists():path.write_bytes(packed)
                        try:
                            decoded,intermediate,details=decode_tile(packed,int(record['crc32_hex'],16),decoder);row.update(details)
                            for folder,data in (('decoded',decoded),('intermediate',intermediate)):
                                digest=sha(data);row[folder+'_sha256']=digest;row[folder+'_file']=folder+'/'+digest+'.bin'
                                path=output/row[folder+'_file']
                                if not path.exists():path.write_bytes(data)
                            counts['crc_verified_tiles']+=1;counts['decoded_bytes']+=len(decoded)
                            counts['kind_'+str(details['compression_kind'])]+=1
                            counts['tiles_with_preserved_tail']+=bool(details['trailing_bytes_hex'])
                        except (ValueError,lzma.LZMAError) as error:
                            row['error']=str(error);failures.append(dict(source=name,tile=record['tile'],error=str(error)))
                        dest.write(json.dumps(row,separators=(',',':'))+'\n')
                        db.execute('INSERT INTO documents VALUES(?,?,?,?)',(name+'#tile/'+str(record['tile']),item['sha256'],'VIRTUAL_TEXTURE_RAW_TILE',json.dumps(row)))
                        if counts['crc_verified_tiles']%500==0:db.commit();print('TEXTURE TILES '+str(counts['crc_verified_tiles']),flush=True)
                files.append(file_report)
                manifests.append(dict(source=name,sha256=item['sha256'],size=item['size'],status='VIRTUAL_TEXTURE_INDEXED_TILES',metadata_file='summary.json',full_file_decoded=False))
        for header in metadata['raw_texture_headers']:
            db.execute('INSERT INTO documents VALUES(?,?,?,?)',(metadata['source']+'#header/'+str(header['index']),metadata['sha256'],'VIRTUAL_TEXTURE_RAW_HEADER',json.dumps(header)))
        manifests.append(dict(source=metadata['source'],sha256=metadata['sha256'],size=metadata['size'],status='VIRTUAL_TEXTURE_INDEX_AND_RAW_HEADERS',metadata_file='../virtual-texture-index-v2/metadata.json',header_semantics_verified=False))
        with (output/'manifest.jsonl').open('x',encoding='utf-8') as dest:
            for row in manifests:dest.write(json.dumps(row)+'\n')
        db.commit();integrity=db.execute('PRAGMA integrity_check').fetchall()
        if integrity!=[('ok',)]:raise ValueError('Virtual texture search integrity failure')
        summary=dict(counts=dict(counts),files=files,failed_tiles=failures,sqlite_integrity=integrity,
                     sized_lzma_sdk_path=str(decoder.path),sized_lzma_sdk_sha256=decoder.sha256,
                     texture_channels_verified=False,unreferenced_bytes_decoded=False,
                     all_game_information_recovered=False,rendering_verified=False)
        (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
        return dict(counts=dict(counts),failed_tiles=len(failures),files=[{k:v for k,v in f.items() if k!='unreferenced_intervals'} for f in files])
    finally:db.close()


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('run');p.add_argument('output')
    p.add_argument('--lzma-sdk',required=True,help='Local bounded LZMA SDK wrapper DLL, compiled from preserved reference source')
    args=p.parse_args();print(json.dumps(build(args.run,args.output,args.lzma_sdk),indent=2))

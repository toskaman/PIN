"""Verify all recovered indexed texture tiles directly against source bytes and native CRCs."""
import argparse
import collections
import hashlib
import json
from pathlib import Path
import sqlite3
import struct
import zlib


def require(value,message):
    if not value:raise ValueError(message)


def sha(raw):return hashlib.sha256(raw).hexdigest()


def verify(run,output):
    run,output=Path(run).resolve(),Path(output);require(not output.exists(),'Preserve prior verification')
    root=run/'virtual-texture-tiles-v2';summary=json.loads((root/'summary.json').read_text())
    require(not summary['failed_tiles'],'Extraction still has explicit tile failures')
    source=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    counts=collections.Counter();streams={};index_buffers={};sources=[]
    try:
        for item in (json.loads(line) for line in (root/'manifest.jsonl').read_text().splitlines()):
            with (source/item['source']).open('rb') as stream:
                require(hashlib.file_digest(stream,'sha256').hexdigest()==item['sha256'],'Installed source changed')
            require((source/item['source']).stat().st_size==item['size'],'Installed source size changed');sources.append(item)
            if not item['source'].endswith('_idx'):streams[item['source']]=(source/item['source']).open('rb')
        index_metadata=json.loads((run/'virtual-texture-index-v2/metadata.json').read_text())
        for block in index_metadata['blocks']:
            index_buffers[block['mip']]=(run/'virtual-texture-index-v2'/block['decoded_file']).read_bytes()
            require(sha(index_buffers[block['mip']])==block['sha256'],'Decoded index hash mismatch')
        rows=set()
        with (root/'tiles.jsonl').open() as manifest:
            for line in manifest:
                row=json.loads(line);key=(row['mip'],row['tile'])
                require(key not in rows,'Duplicate tile');rows.add(key)
                offset,crc,size=struct.unpack_from('<QII',index_buffers[row['mip']],row['tile']*16)
                require((offset,crc,size)==(row['offset'],int(row['crc32_hex'],16),row['packed_bytes']),'Tile differs from raw decoded index')
                stream=streams[row['source']];stream.seek(offset);packed=stream.read(size)
                require(len(packed)==size and sha(packed)==row['packed_sha256'],'Source tile hash/length mismatch')
                require((root/row['packed_file']).read_bytes()==packed,'Saved compressed tile differs')
                decoded=(root/row['decoded_file']).read_bytes();intermediate=(root/row['intermediate_file']).read_bytes()
                require(len(decoded)==len(intermediate)==49152,'Decoded tile length mismatch')
                require(sha(decoded)==row['decoded_sha256'] and sha(intermediate)==row['intermediate_sha256'],'Decoded tile digest mismatch')
                require((zlib.crc32(decoded[:16384])^zlib.crc32(decoded[16384:32768])^zlib.crc32(decoded[32768:]))==crc,'Native combined CRC mismatch')
                cursor=(12 if row['compression_kind']==16 else 9)+sum(row['segment_consumed_bytes'])
                if row['compression_kind']==13:cursor+=49152
                require(packed[cursor:].hex()==row['trailing_bytes_hex'],'Tail preservation mismatch')
                counts['crc_verified_tiles']+=1;counts['decoded_bytes']+=len(decoded)
                counts['kind_'+str(row['compression_kind'])]+=1
                counts['tiles_with_preserved_tail']+=bool(row['trailing_bytes_hex'])
        expected={(b['mip'],r['tile']) for b in index_metadata['blocks'] if b['mip']>=3 for r in b['nonempty_records']}
        require(rows==expected,'Installed tile denominator mismatch')
        require(dict(counts)==summary['counts'],'Extraction count mismatch')
        intervals={}
        for file in summary['files']:
            if file.get('status')=='NOT_INSTALLED':continue
            require(file['indexed_payload_bytes']+file['unreferenced_bytes']==file['size'],'File coverage denominator mismatch')
            end=0;gaps=[]
            block=index_metadata['blocks'][int(file['source'][-1])]
            for start,stop in sorted((r['offset'],r['offset']+r['packed_bytes']) for r in block['nonempty_records']):
                require(end<=start<stop<=file['size'],'Indexed interval overlap/source bound mismatch')
                if start>end:gaps.append(dict(offset=end,bytes=start-end))
                end=stop
            if end<file['size']:gaps.append(dict(offset=end,bytes=file['size']-end))
            require(gaps==file['unreferenced_intervals'],'Unreferenced intervals mismatch');intervals[file['source']]=file['unreferenced_bytes']
        integrity={}
        for path in ('virtual-texture-tiles-v2/search.sqlite','assets-v8.sqlite','search-archives-v2.sqlite'):
            with sqlite3.connect(f'{(run/path).as_uri()}?mode=ro',uri=True) as db:
                checked=db.execute('PRAGMA integrity_check').fetchall();require(checked==[('ok',)],'SQLite integrity failed');integrity[path]=checked
                if path=='assets-v8.sqlite':
                    require(db.execute("SELECT count(*) FROM contained WHERE kind='VIRTUAL_TEXTURE_TILE'").fetchone()[0]==len(rows),'Catalog tile denominator mismatch')
        report=dict(status='VERIFIED',counts=dict(counts),source_hashes=sources,sqlite_integrity=integrity,
                    unreferenced_bytes_by_file=intervals,unreferenced_bytes_decoded=False,
                    missing_mips=[0,1,2],missing_mip_indexed_tiles=sum(len(index_metadata['blocks'][i]['nonempty_records']) for i in (0,1,2)),
                    installed_index_sha256=index_metadata['sha256'],sdk_sha256=summary['sized_lzma_sdk_sha256'],
                    texture_channel_semantics_verified=False,rendering_verified=False,all_game_information_recovered=False)
        with output.open('x',encoding='utf-8') as dest:json.dump(report,dest,indent=2)
        return {k:v for k,v in report.items() if k not in ('source_hashes','sqlite_integrity')}
    finally:
        for stream in streams.values():stream.close()


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('run');p.add_argument('output');args=p.parse_args()
    print(json.dumps(verify(args.run,args.output),indent=2))

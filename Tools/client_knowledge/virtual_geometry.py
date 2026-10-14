"""Extract v3 virtual geometry page records with bounded offsets, LZMA and native CRC checks."""
import argparse
import collections
import hashlib
import json
from pathlib import Path
import sqlite3
import struct
import zlib

try:
    from .resource_archives import digest, words
    from .texture_archives import raw_lzma
except ImportError:
    from resource_archives import digest, words
    from texture_archives import raw_lzma


def parse_index(data, geometry_size):
    version,=words(data,0,1)
    if version!=3 or len(data)<9 or data[4] not in (0,1): raise ValueError('Unsupported virtual geometry index')
    usage=data[4];count,=words(data,5,1);cursor=9;pages=[];data_cursor=0
    if count>(len(data)-cursor)//14: raise ValueError('Virtual page count exceeds index bound')
    for index in range(count):
        start=cursor
        if cursor+14>len(data): raise ValueError('Truncated virtual page record')
        offset,crc,records=struct.unpack_from('<QIH',data,cursor);cursor+=14
        if records>2048: raise ValueError('Virtual page record count exceeds native limit')
        page=dict(index=index,index_offset=start,payload_offset=offset,crc32_hex=f'{crc:08x}',record_count=records,packed_bytes=0)
        if records:
            if cursor+2>len(data): raise ValueError('Truncated virtual page compressed length')
            packed,=struct.unpack_from('<H',data,cursor);cursor+=2
            if packed<7 or offset!=data_cursor or offset+packed>geometry_size:
                raise ValueError('Virtual geometry data is noncontiguous or out of bounds')
            data_cursor+=packed;page['packed_bytes']=packed
            if usage:
                if cursor+256>len(data): raise ValueError('Truncated virtual page usage bits')
                bits=data[cursor:cursor+256];cursor+=256
                page.update(usage_bits_hex=bits.hex(),usage_population=sum(byte.bit_count() for byte in bits),
                            usage_population_matches_record_count=sum(byte.bit_count() for byte in bits)==records)
        page['index_end']=cursor;pages.append(page)
    references,=words(data,cursor,1);cursor+=4
    if cursor+12*references!=len(data) or data_cursor!=geometry_size:
        raise ValueError('Virtual geometry index/data does not consume exact EOF')
    raw_refs=[dict(index=i,offset=cursor+12*i,raw_words=list(words(data,cursor+12*i,3))) for i in range(references)]
    return dict(version=version,has_usage_bits=bool(usage),pages=pages,references=raw_refs,
                consumed_index_bytes=len(data),consumed_geometry_bytes=data_cursor,
                native_index_writer='012c4f70',native_repack_layout='012c6770',reference_word_meanings_verified=False)


def decode_page(packed, count, crc):
    if not packed or packed[0] not in (0,1) or not 1<=count<=2048:
        raise ValueError('Unsupported virtual geometry page flag/count')
    stride=27 if packed[0] else 23
    full,compression=raw_lzma(packed[1:],count*stride,max_preserved_surplus=64)
    body=full[:count*stride]
    if zlib.crc32(body)!=crc: raise ValueError('Virtual geometry page CRC mismatch')
    return full,dict(record_flag=packed[0],record_stride=stride,record_count=count,
                     declared_bytes=len(body),full_decoded_sha256=digest(full),body_sha256=digest(body),
                     compression=compression,crc_verified=True,record_semantics_verified=False)


def build(run,output):
    run,output=Path(run),Path(output);output.mkdir(parents=True,exist_ok=False)
    for folder in ('packed','decoded'): (output/folder).mkdir()
    source=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    inventory={r['source']:r for r in [json.loads(l) for l in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines()]}
    names=('system/vg/static.vgeo_idx','system/vg/static.vgeo');inputs=[]
    for name in names:
        row=inventory[name]
        with (source/name).open('rb') as stream: sha=hashlib.file_digest(stream,'sha256').hexdigest()
        if sha!=row['sha256']: raise ValueError('Virtual geometry source changed since inventory')
        inputs.append(row)
    report=parse_index((source/names[0]).read_bytes(),inputs[1]['size'])
    failures=[];counts=collections.Counter();bytes_decoded=0
    db=sqlite3.connect(output/'search.sqlite')
    db.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED,sha256 UNINDEXED,kind UNINDEXED,content)')
    try:
        with (source/names[1]).open('rb') as stream:
            for page in report['pages']:
                if not page['record_count']: counts['empty_pages']+=1;continue
                stream.seek(page['payload_offset']);blob=stream.read(page['packed_bytes'])
                if len(blob)!=page['packed_bytes']: raise ValueError('Short virtual geometry read')
                sha=digest(blob);page['packed_sha256']=sha;page['packed_file']='packed/'+sha+'.bin'
                path=output/page['packed_file']
                if not path.exists():path.write_bytes(blob)
                try:
                    full,details=decode_page(blob,page['record_count'],int(page['crc32_hex'],16));page.update(details)
                    bytes_decoded+=len(full);page['decoded_file']='decoded/'+details['full_decoded_sha256']+'.bin'
                    path=output/page['decoded_file']
                    if not path.exists():path.write_bytes(full)
                    counts['crc_verified_pages']+=1;counts['raw_records']+=page['record_count']
                    counts['stride_'+str(page['record_stride'])]+=1
                    if page['compression']['surplus_bytes_hex']:counts['pages_with_preserved_surplus']+=1
                except ValueError as error:
                    page['error']=str(error);failures.append(dict(index=page['index'],error=str(error)))
                counts['usage_population_mismatches']+=not page.get('usage_population_matches_record_count',True)
                db.execute('INSERT INTO documents VALUES(?,?,?,?)',(names[1]+'#page/'+str(page['index']),inputs[1]['sha256'],'VIRTUAL_GEOMETRY_RAW_PAGE',json.dumps(page)))
                if page['index']%1000==0:db.commit();print('GEOMETRY PAGE '+str(page['index']),flush=True)
        db.commit();integrity=db.execute('PRAGMA integrity_check').fetchall()
        if integrity!=[('ok',)]:raise ValueError('Virtual geometry search integrity failed')
        (output/'metadata.json').write_text(json.dumps(report,separators=(',',':')),encoding='utf-8')
        with (output/'manifest.jsonl').open('x',encoding='utf-8') as dest:
            for row in inputs:dest.write(json.dumps(dict(source=row['source'],sha256=row['sha256'],size=row['size'],status='VIRTUAL_GEOMETRY_PAGE_LAYOUT_AND_RAW_RECORDS',metadata_file='metadata.json',record_semantics_verified=False))+'\n')
        summary=dict(pages=len(report['pages']),counts=dict(counts),reference_records=len(report['references']),
                     full_decoded_bytes=bytes_decoded,failed_pages=failures,sqlite_integrity=integrity,
                     all_game_information_recovered=False,collision_or_rendering_verified=False)
        (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8');return summary
    finally:db.close()


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('run');p.add_argument('output');args=p.parse_args()
    print(json.dumps(build(args.run,args.output),indent=2))

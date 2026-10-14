"""Bounded LMTD low-mip texture and OVLM serialized-mask extraction from exact client data."""
import argparse
import collections
import io
import json
import lzma
from pathlib import Path
import sqlite3
import struct
from PIL import Image

try:
    from .resource_archives import digest, words
except ImportError:
    from resource_archives import digest, words


def raw_lzma(data, declared_size, maximum=64*1024*1024, max_preserved_surplus=0):
    if len(data) < 6 or not 0 <= declared_size <= maximum or not 0 <= max_preserved_surplus <= 64:
        raise ValueError('LZMA header/declared size exceeds bound')
    prop = data[0]; dictionary, = struct.unpack_from('<I', data, 1)
    lc, lp, pb = prop % 9, (prop // 9) % 5, prop // 45
    if prop >= 225 or lc+lp > 4 or not 4096 <= dictionary <= maximum:
        raise ValueError('Unsupported/unsafe LZMA properties')
    try:
        decoder = lzma.LZMADecompressor(format=lzma.FORMAT_RAW, filters=[dict(
            id=lzma.FILTER_LZMA1, dict_size=dictionary, lc=lc, lp=lp, pb=pb)])
        output = decoder.decompress(data[5:], max_length=declared_size+max_preserved_surplus+1)
    except lzma.LZMAError as error:
        raise ValueError('Invalid raw LZMA stream: '+str(error)) from error
    if not declared_size <= len(output) <= declared_size+max_preserved_surplus or decoder.unused_data or (not decoder.eof and not decoder.needs_input):
        raise ValueError('LZMA size/unused compressed bytes mismatch')
    return output, dict(properties_hex=data[:5].hex(), dictionary_size=dictionary,
                        lc=lc, lp=lp, pb=pb, end_marker_seen=decoder.eof,
                        decoded_sha256=digest(output), decoded_bytes=len(output),
                        declared_decoded_bytes=declared_size, surplus_bytes_hex=output[declared_size:].hex(),
                        surplus_meaning_verified=False,
                        size_delimited_stream_without_end_marker_supported=True)


def lowmip_directory(data):
    if data[:4] != b'LMTD': raise ValueError('Invalid LMTD signature')
    decoded_size, packed_size = words(data, 4, 2)
    base = 12+packed_size
    if base > len(data): raise ValueError('LMTD metadata exceeds file')
    decoded, compression = raw_lzma(data[12:base], decoded_size)
    count, = words(decoded, 0, 1); cursor=4; entries=[]; names=set(); payload_cursor=0
    if count > (len(decoded)-4)//89: raise ValueError('LMTD record count exceeds metadata bound')
    for _ in range(count):
        end = decoded.find(b'\0', cursor)
        if end < 0 or end-cursor > 4096: raise ValueError('Missing/oversized LMTD resource name')
        name=decoded[cursor:end].decode('utf-8'); start=cursor; cursor=end+1
        header=words(decoded, cursor, 6)
        if cursor+88 > len(decoded): raise ValueError('Truncated LMTD texture metadata')
        pixel=decoded[cursor+24:cursor+56]; caps=decoded[cursor+56:cursor+72]
        skip, size, offset, packed = words(decoded, cursor+72, 4); cursor+=88
        if name in names or offset != payload_cursor or base+offset+packed > len(data):
            raise ValueError('Duplicate LMTD name or noncontiguous/out-of-bounds texture data')
        # DDS dwMipMapCount is unused for a single surface. Preserve raw zero;
        # use one effective level only when the mipmap-count flag is absent.
        mip_count = header[5] or (1 if not header[0] & 0x20000 else 0)
        if skip > 31 or header[1] < 1 or header[2] < 1 or not skip < mip_count <= 32:
            raise ValueError('Invalid LMTD dimensions/mip count')
        if len(pixel)!=32 or words(pixel, 0, 1)[0]!=32: raise ValueError('Invalid LMTD DDS pixel format')
        names.add(name); payload_cursor+=packed
        entries.append(dict(source_name=name, metadata_offset=start, metadata_end=cursor,
                            original_dds_words=list(header), pixel_format_hex=pixel.hex(), caps_hex=caps.hex(),
                            pixel_fourcc=pixel[8:12].decode('ascii', 'replace'), first_mip=skip,
                            low_width=max(1, header[1]>>skip), low_height=max(1, header[2]>>skip),
                            low_depth=max(1, header[3]>>skip) if header[0] & 0x800000 else 0,
                            low_mip_count=mip_count-skip, decoded_bytes=size,
                            payload_offset=base+offset, packed_bytes=packed,
                            packed_sha256=digest(memoryview(data)[base+offset:base+offset+packed])))
    if cursor!=len(decoded) or base+payload_cursor!=len(data):
        raise ValueError('LMTD metadata/data does not consume exact EOF')
    return decoded, dict(entries=entries, metadata_compression=compression, metadata_bytes=len(decoded),
                         consumed_file_bytes=len(data), reader_function='012b44b0', decompressor_function='012b4440',
                         higher_mips_recovered=False, texture_runtime_relationships_verified=False)


def derived_dds(entry, body):
    if len(body)!=entry['decoded_bytes']: raise ValueError('DDS body length differs from LMTD metadata')
    flags, _, _, original_depth, _, _ = entry['original_dds_words']
    depth=max(1, original_depth>>entry['first_mip']) if flags & 0x800000 else 0
    pixel=bytes.fromhex(entry['pixel_format_hex']); caps=bytes.fromhex(entry['caps_hex'])
    width, height=entry['low_width'], entry['low_height']; fourcc=pixel[8:12]
    if fourcc in (b'DXT1', b'DXT3', b'DXT5'):
        pitch=max(1, (width+3)//4)*max(1, (height+3)//4)*(8 if fourcc==b'DXT1' else 16)
    else:
        bits,=words(pixel, 12, 1); pitch=(width*bits+7)//8
    header=struct.pack('<7I', 124, flags, height, width, pitch, depth, entry['low_mip_count'])
    return b'DDS '+header+b'\0'*44+pixel+caps+b'\0'*4+body


def overlay_mask(data):
    if data[:4]!=b'OVLM': raise ValueError('Invalid OVLM signature')
    version, width, height, count=words(data, 4, 4)
    if version!=1 or not 1<=count<=64 or width<1 or height<1:
        raise ValueError('Unsupported OVLM version/dimensions/level count')
    sizes=words(data, 20, count); cursor=20+4*count; levels=[]
    for index, length in enumerate(sizes):
        start=cursor; end=start+length
        if end>len(data): raise ValueError('OVLM level exceeds file')
        primary_size,=words(data, cursor, 1); cursor+=4
        if cursor+primary_size+1>end: raise ValueError('OVLM primary region exceeds level')
        primary=data[cursor:cursor+primary_size]; cursor+=primary_size
        secondary_count=data[cursor]; cursor+=1
        if secondary_count>64: raise ValueError('OVLM secondary count exceeds native limit')
        secondary=[]
        for _ in range(secondary_count):
            if cursor+5>end: raise ValueError('Truncated OVLM secondary record')
            tag=data[cursor]; length,=words(data, cursor+1, 1); cursor+=5
            if cursor+length>end: raise ValueError('OVLM secondary region exceeds level')
            secondary.append(dict(tag=tag, offset=cursor, size=length,
                                  data_bytes_hex=data[cursor:cursor+length].hex()))
            cursor+=length
        if cursor!=end: raise ValueError('OVLM unconsumed level bytes')
        levels.append(dict(index=index, offset=start, size=end-start, primary_bytes_hex=primary.hex(),
                           secondary_records=secondary, sha256=digest(memoryview(data)[start:end])))
    if cursor!=len(data): raise ValueError('OVLM trailing bytes')
    return dict(version=version, width=width, height=height, levels=levels, consumed_bytes=cursor,
                reader_function='015e76d0', mask_pixels_decoded=False,
                structure_provenance='Native reader and exact byte boundaries; bit encoding and overlay-layer meanings remain unverified')


def build(run, output):
    run, output=Path(run), Path(output); output.mkdir(parents=True, exist_ok=False)
    for name in ('packed', 'decoded', 'dds', 'png', 'metadata'): (output/name).mkdir()
    root=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    inventory=[json.loads(line) for line in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines()]
    chosen=[r for r in inventory if r['source']=='system/vt/lowmiptextures.pak' or Path(r['source']).suffix.lower()=='.ovlmask']
    db=sqlite3.connect(output/'search.sqlite')
    db.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED,sha256 UNINDEXED,kind UNINDEXED,content)')
    counts=collections.Counter(); failures=[]; png_failures=[]; decoded_bytes=0
    def store(folder, sha, extension, data):
        path=output/folder/(sha+extension)
        if not path.exists(): path.write_bytes(data)
        return str(path.relative_to(output))
    try:
        with (output/'manifest.jsonl').open('x', encoding='utf-8') as manifest:
            for row in chosen:
                data=(root/row['source']).read_bytes()
                if digest(data)!=row['sha256']: raise ValueError('Source changed since inventory')
                record={k:row[k] for k in ('source', 'sha256', 'size')}
                if row['source'].endswith('.pak'):
                    decoded, report=lowmip_directory(data)
                    record['decoded_directory_file']=store('decoded', digest(decoded), '.directory.bin', decoded)
                    for entry in report['entries']:
                        blob=data[entry['payload_offset']:entry['payload_offset']+entry['packed_bytes']]
                        entry['packed_file']=store('packed', entry['packed_sha256'], '.lzma', blob)
                        try:
                            full_body, compression=raw_lzma(blob, entry['decoded_bytes'], max_preserved_surplus=64)
                            decoded_bytes+=len(full_body); entry['compression']=compression
                            entry['decoded_file']=store('decoded', digest(full_body), '.full-body.bin', full_body)
                            body=full_body[:entry['decoded_bytes']]
                            entry['dds_body_file']=store('decoded', digest(body), '.dds-body.bin', body)
                            if compression['surplus_bytes_hex']: counts['textures_with_preserved_surplus']+=1
                            dds=derived_dds(entry, body); entry['derived_dds_file']=store('dds', digest(dds), '.dds', dds)
                            entry['dds_is_derived_from_low_mips']=True; entry['status']='LOW_MIPS_BYTES_AND_DERIVED_DDS'
                            try:
                                with Image.open(io.BytesIO(dds)) as img:
                                    img.load()
                                    if img.size!=(entry['low_width'], entry['low_height']): raise ValueError('DDS decoded image dimensions mismatch')
                                    png=io.BytesIO(); img.save(png, format='PNG'); png_bytes=png.getvalue()
                                entry['png_file']=store('png', digest(png_bytes), '.png', png_bytes)
                                caps2,=words(bytes.fromhex(entry['caps_hex']), 4, 1)
                                entry['png_scope']='FIRST_VOLUME_SLICE_BASE_MIP' if entry['low_depth'] else ('FIRST_CUBE_FACE_BASE_MIP' if caps2 & 0x200 else 'BASE_2D_MIP')
                                entry['status']='LOW_MIPS_PIXEL_DECODED'; counts['png_decoded']+=1
                            except (OSError, ValueError, NotImplementedError) as error:
                                entry['png_decode_error']=str(error)
                                png_failures.append(dict(source_name=entry['source_name'], error=str(error), fourcc=entry['pixel_fourcc']))
                            counts['textures_decoded']+=1
                        except (ValueError, UnicodeError, struct.error) as error:
                            entry.update(status='TEXTURE_DECODE_FAILED_PRESERVED', error=str(error))
                            failures.append(dict(source_name=entry['source_name'], error=str(error)))
                    record['status']='LMTD_DIRECTORY_AND_TEXTURES'
                else:
                    report=overlay_mask(data); counts['overlay_levels']+=len(report['levels'])
                    record['status']='OVLM_SERIALIZED_LAYOUT'; record['mask_pixels_decoded']=False
                record['metadata_file']=store('metadata', row['sha256'], '.container.json', json.dumps(report, separators=(',', ':')).encode())
                db.execute('INSERT INTO documents VALUES(?,?,?,?)', (row['source'], row['sha256'], record['status'], json.dumps(report)))
                manifest.write(json.dumps(record)+'\n'); counts['files']+=1; db.commit()
                print('EXTRACTED '+row['source'], flush=True)
        integrity=db.execute('PRAGMA integrity_check').fetchall()
        if integrity!=[('ok',)]: raise ValueError('Texture archive index integrity failed')
        summary=dict(counts=dict(counts), decoded_texture_bytes=decoded_bytes, texture_failures=failures,
                     png_failures=png_failures, sqlite_integrity=integrity,
                     all_game_information_recovered=False, high_resolution_texture_recovery_complete=False)
        (output/'summary.json').write_text(json.dumps(summary, indent=2), encoding='utf-8')
        return summary
    finally: db.close()


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__); parser.add_argument('run'); parser.add_argument('output')
    args=parser.parse_args(); result=build(args.run, args.output)
    print(json.dumps({k:v for k,v in result.items() if k not in ('texture_failures', 'png_failures')}, indent=2))
    print('Texture failures:', len(result['texture_failures']), 'PNG failures:', len(result['png_failures']))

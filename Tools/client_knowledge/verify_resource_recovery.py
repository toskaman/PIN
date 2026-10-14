"""Independently compare archive outputs with installed container bytes and DDS mip payloads."""
import argparse
import collections
import hashlib
import json
from pathlib import Path
import sqlite3
import struct
import zlib
from PIL import Image

try:
    from .asset_lookup import contained
except ImportError:
    from asset_lookup import contained


def sha(data):
    return hashlib.sha256(data).hexdigest()


def rows(path):
    return [json.loads(line) for line in path.read_text(encoding='utf-8').splitlines()]


def verify(run):
    run=Path(run); source=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    inventory={r['source']:r for r in rows(run/'corpus-expanded/manifest.jsonl')}
    inventory_casefold={name.casefold():row for name,row in inventory.items()}
    if len(inventory_casefold)!=len(inventory): raise ValueError('Case-insensitive source collision in Windows inventory')
    counts=collections.Counter(); checked_aface=set(); outputs=[]; dds_comparison=collections.Counter(); visual_samples=[]
    for folder in ('resource-archives-v1', 'texture-archives-v4', 'shader-archives-v1'):
        root=run/folder
        summary=json.loads((root/'summary.json').read_text(encoding='utf-8'))
        assert summary['all_game_information_recovered'] is False
        for row in rows(root/'manifest.jsonl'):
            original=(source/row['source']).read_bytes()
            assert sha(original)==row['sha256']==inventory[row['source']]['sha256']
            assert len(original)==row['size']
            counts['verified_installed_containers']+=1
            path=root/row['metadata_file']; metadata_bytes=path.read_bytes(); report=json.loads(metadata_bytes)
            outputs.append(dict(path=str(path.relative_to(run)), sha256=sha(metadata_bytes)))
            if row['source'].endswith('.lpf'):
                cursor=16+8*len(report['entries'])
                for entry in report['entries']:
                    assert entry['offset']==cursor
                    cursor+=entry['size']; blob=original[entry['offset']:cursor]
                    digest=entry['sha256']; assert sha(blob)==digest
                    assert entry['status']=='AFACE_SERIALIZED_LAYOUT'
                    counts['verified_lpf_entries']+=1
                    if digest in checked_aface: continue
                    assert (root/entry['blob_file']).read_bytes()==blob
                    decoded=zlib.decompress(blob[13:]); declared=struct.unpack_from('<I', blob, 9)[0]
                    assert len(decoded)==declared==entry['decoded_bytes']
                    assert sha(decoded)==entry['decoded_sha256']
                    assert (root/entry['decoded_file']).read_bytes()==decoded
                    details_path=root/entry['metadata_file']; details_bytes=details_path.read_bytes(); details=json.loads(details_bytes)
                    assert details['consumed_decoded_bytes']==len(decoded)
                    for layer in details['layers']:
                        start=layer['payload_offset']; end=start+layer['payload_bytes']
                        assert sha(decoded[start:end])==layer['payload_sha256']
                    outputs.append(dict(path=str(details_path.relative_to(run)), sha256=sha(details_bytes)))
                    checked_aface.add(digest)
                assert cursor==len(original)
            elif row['source']=='system/bin/inspector.pak':
                assert report['consumed_bytes']==len(original)
                for entry in report['entries']:
                    blob=original[entry['offset']:entry['offset']+entry['size']]
                    assert sha(blob)==entry['sha256']; assert (root/entry['blob_file']).read_bytes()==blob
                    counts['verified_inspector_resources']+=1
            elif row['source']=='system/vt/lowmiptextures.pak':
                assert report['consumed_file_bytes']==len(original)
                for entry in report['entries']:
                    blob=original[entry['payload_offset']:entry['payload_offset']+entry['packed_bytes']]
                    assert sha(blob)==entry['packed_sha256']; assert (root/entry['packed_file']).read_bytes()==blob
                    full=(root/entry['decoded_file']).read_bytes(); body=(root/entry['dds_body_file']).read_bytes()
                    assert sha(full)==entry['compression']['decoded_sha256']
                    assert full[:entry['decoded_bytes']]==body
                    assert full[entry['decoded_bytes']:].hex()==entry['compression']['surplus_bytes_hex']
                    dds_path=root/entry['derived_dds_file']; dds=dds_path.read_bytes()
                    assert dds[:4]==b'DDS ' and dds[128:]==body
                    assert struct.unpack_from('<II', dds, 12)==(entry['low_height'], entry['low_width'])
                    assert struct.unpack_from('<I', dds, 24)[0]==entry['low_depth']
                    assert sha(dds)==dds_path.stem
                    counts['verified_texture_payloads']+=1
                    installed=source/'system/assetdb'/entry['source_name'].replace('\\','/')
                    assert installed.is_file()
                    installed_source=installed.relative_to(source).as_posix()
                    with installed.open('rb') as stream: installed_sha=hashlib.file_digest(stream, 'sha256').hexdigest()
                    assert installed_sha==inventory_casefold[installed_source.casefold()]['sha256']
                    if entry['pixel_fourcc'] in ('DXT1', 'DXT3', 'DXT5'):
                        _, width, height, depth, _, _=entry['original_dds_words']; is_volume=entry['low_depth']>0
                        offset=128; block=8 if entry['pixel_fourcc']=='DXT1' else 16
                        for _ in range(entry['first_mip']):
                            offset+=max(1,(width+3)//4)*max(1,(height+3)//4)*block*(max(1, depth) if is_volume else 1)
                            width=max(1,width>>1); height=max(1,height>>1); depth=max(1,depth>>1)
                        with installed.open('rb') as stream: stream.seek(offset); compared=stream.read(len(body))
                        assert compared==body, 'Installed DDS low-mip mismatch: '+entry['source_name']
                        dds_comparison['exact_matching_compressed_dds']+=1
                    else: dds_comparison['other_formats_not_byte_range_compared']+=1
                    if 'png_file' in entry:
                        path=root/entry['png_file']; assert sha(path.read_bytes())==path.stem
                        with Image.open(path) as image:
                            image.load(); assert image.size==(entry['low_width'],entry['low_height'])
                        counts['verified_png_files']+=1
                        if len(visual_samples)<3: visual_samples.append(dict(source_name=entry['source_name'], path=str(path.resolve()), scope=entry['png_scope']))
            elif row['source'].endswith('.shdpak'):
                assert report['consumed_bytes']==len(original)
                assert report['unresolved_variant_references']==[]
                for entry in report['shaders']:
                    blob=original[entry['bytecode_offset']:entry['bytecode_offset']+entry['bytecode_size']]
                    assert sha(blob)==entry['sha256']; assert (root/entry['bytecode_file']).read_bytes()==blob
                    assert entry['status']=='D3D_BYTECODE_DISASSEMBLED'
                    assert sha((root/entry['assembly_file']).read_bytes())==entry['assembly_sha256']
                    counts['verified_shader_bytecodes_and_assemblies']+=1
                counts['verified_shader_variant_links']+=sum(len(n['variants']) for n in report['named_sets'])
            elif row['source'].endswith('.ovlmask'):
                assert report['consumed_bytes']==len(original)
                for level in report['levels']:
                    assert sha(original[level['offset']:level['offset']+level['size']])==level['sha256']
                    counts['verified_overlay_levels']+=1
            else:
                for node in report['nodes']:
                    assert sha(original[node['payload_offset']:node['end_offset']])==node['payload_sha256']
                    counts['verified_node_candidates']+=1
                assert report['rejected_candidates']==[]
        connection=sqlite3.connect(f'{(root/"search.sqlite").resolve().as_uri()}?mode=ro', uri=True)
        assert connection.execute('PRAGMA integrity_check').fetchall()==[('ok',)]
        connection.close()
    counts['verified_unique_aface_payloads']=len(checked_aface)
    db_path=run/'assets-v6.sqlite'; connection=sqlite3.connect(f'{db_path.resolve().as_uri()}?mode=ro', uri=True)
    assert connection.execute('PRAGMA integrity_check').fetchall()==[('ok',)]
    contained_counts=dict(connection.execute('SELECT kind,count(*) FROM contained GROUP BY kind').fetchall())
    assert contained_counts==dict(LIPSYNC_DIALOG=41292, INSPECTOR_RESOURCE=381, LOW_MIP_TEXTURE=2464, SHADER_BYTECODE=9753)
    assert contained(db_path, '10979')[0]['kind']=='LIPSYNC_DIALOG'
    assert contained(db_path, '00118090.dds')[0]['details']['png_scope']=='BASE_2D_MIP'
    assert contained(db_path, 'b03a65054f8c9426')[0]['kind']=='SHADER_BYTECODE'
    assert contained(db_path, 'AdvancedSearchController.js')[0]['kind']=='INSPECTOR_RESOURCE'
    connection.close()
    return dict(status='VERIFIED', counts=dict(counts), installed_dds_comparison=dict(dds_comparison),
                contained_counts=contained_counts, metadata_outputs=outputs, visual_samples=visual_samples,
                all_game_information_recovered=False, release_certified=False)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__); parser.add_argument('run'); parser.add_argument('output')
    args=parser.parse_args(); output=Path(args.output)
    if output.exists(): raise FileExistsError('Preserve previous verification')
    report=verify(args.run); output.write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps({k:v for k,v in report.items() if k not in ('metadata_outputs','visual_samples')}, indent=2))

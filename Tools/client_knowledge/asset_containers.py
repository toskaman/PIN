"""Recover validated container payloads and partial spatial metadata; preserve undecoded tails."""
import argparse
import collections
import hashlib
import json
import math
from pathlib import Path
import struct
import zlib


def unpack(fmt, data, offset):
    if offset + struct.calcsize(fmt) > len(data):
        raise ValueError('Truncated container')
    return struct.unpack_from(fmt, data, offset)


def worldmap(data, max_output=512*1024*1024):
    if len(data) < 77 or data[:4] != b'GTNO':
        raise ValueError('Not a supported GTNO container')
    versions = unpack('<III', data, 4)
    if versions[0] != 2:
        raise ValueError(f'Unsupported GTNO version: {versions}')
    expected, compressed = unpack('<II', data, 69)
    if not 0 < expected <= max_output or compressed < 6 or len(data) != 77 + compressed:
        raise ValueError('Invalid GTNO declared sizes or output limit')
    decoder = zlib.decompressobj()
    try:
        payload = decoder.decompress(data[77:], expected+1)
    except zlib.error as error:
        raise ValueError('Invalid GTNO compressed stream/checksum') from error
    if len(payload) != expected or not decoder.eof or decoder.unused_data or decoder.unconsumed_tail:
        raise ValueError('GTNO decompression length or stream boundary mismatch')
    return dict(magic='GTNO', versions=versions, header_last=unpack('<I',data,16)[0],
                header_second=unpack('<I',data,20)[0], position_vectors=unpack('<9f',data,24),
                declared_decoded_bytes=expected, compressed_bytes=compressed,
                payload_sha256=hashlib.sha256(payload).hexdigest(), payload_semantics_decoded=False), payload


def zone(data):
    if data[:4] != b'ZONE':
        raise ValueError('Not a ZONE container')
    version, timestamp, size = unpack('<IqI',data,4)
    if version != 8 or not 1 <= size <= 65536 or 20+size > len(data) or data[20+size-1] != 0:
        raise ValueError('Unsupported version, invalid zone name or truncated container')
    name = data[20:20+size-1].decode('utf-8')
    return dict(magic='ZONE', version=version, timestamp_raw_microseconds=timestamp, name=name,
                header_bytes=20+size, remaining_bytes=len(data)-20-size, fully_decoded=False)


def mesh_vertices(data):
    if data[:5] != b'bMesh':
        raise ValueError('Not a bMesh container')
    version, usage = unpack('<HB',data,5)
    if version != 32:
        raise ValueError(f'Unsupported bMesh version: {version}')
    bounds = unpack('<6f',data,8)
    tangent_type, tangent_split, count = unpack('<BBi',data,32)
    end = 38 + count*12
    if count < 0 or end > len(data) or tangent_split not in (0,1):
        raise ValueError('Invalid vertex count or truncated bMesh')
    vertices = [list(row) for row in struct.iter_unpack('<3f', data[38:end])]
    if not all(math.isfinite(value) for value in bounds) or not all(math.isfinite(value) for row in vertices for value in row):
        raise ValueError('Non-finite spatial coordinates')
    return dict(magic='bMesh',version=version,mesh_usage=usage,bounds=bounds,tangent_type=tangent_type,
                tangent_split=bool(tangent_split),vertices=count,remaining_bytes=len(data)-end,
                fully_decoded=False,collision_geometry_verified=False), vertices


def build(run, output):
    run, output = Path(run), Path(output)
    output.mkdir(parents=True,exist_ok=False)
    root = Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    counts = collections.Counter()
    unique = {}
    vertices_total = 0
    with (output/'manifest.jsonl').open('x',encoding='utf-8') as dest:
        for line in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines():
            record = json.loads(line)
            if not record['source'].startswith('system/'):
                continue
            suffix = Path(record['source']).suffix.lower()
            if suffix not in ('.worldmap','.zone','.bmesh'):
                continue
            metadata = dict(source=record['source'],sha256=record['sha256'],size=record['size'])
            try:
                if record['sha256'] in unique:
                    metadata.update(unique[record['sha256']])
                else:
                    data = (root/record['source']).read_bytes()
                    if hashlib.sha256(data).hexdigest() != record['sha256']:
                        raise ValueError('Source changed since inventory')
                    if suffix == '.worldmap':
                        content,payload = worldmap(data)
                        path = f"{record['sha256']}.decoded.bin"
                        (output/path).write_bytes(payload)
                        content.update(status='CONTAINER_DECOMPRESSED_PAYLOAD_OPAQUE',payload_file=path)
                    elif suffix == '.zone':
                        content = dict(zone(data),status='ZONE_HEADER_ONLY')
                    else:
                        content,vertices = mesh_vertices(data)
                        path = f"{record['sha256']}.vertices.json"
                        (output/path).write_text(json.dumps(vertices,separators=(',',':')),encoding='utf-8')
                        vertices_total += len(vertices)
                        content.update(status='MESH_VERTICES_AND_BOUNDS_ONLY',vertices_file=path)
                    unique[record['sha256']] = content
                    metadata.update(content)
            except (ValueError, OSError, UnicodeError) as error:
                metadata.update(status='NOT_DECODED',error=str(error))
            counts[metadata['status']]+=1
            dest.write(json.dumps(metadata,allow_nan=False)+'\n')
    summary = dict(statuses=dict(counts),files=sum(counts.values()),unique_decoded_hashes=len(unique),
                   unique_vertices_exported=vertices_total,fully_decoded_assets=False,
                   parser_provenance='FauFau 1.5.4 WorldMap/Zone/BMesh32 inspected; bounded Python reader')
    (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
    return summary


if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run');parser.add_argument('output')
    args=parser.parse_args()
    print(json.dumps(build(args.run,args.output),indent=2))

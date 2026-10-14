"""Independently check saved virtual geometry pages against the installed index/data."""
import argparse
import collections
import hashlib
import json
from pathlib import Path
import sqlite3
import struct
import zlib


def sha(data):
    return hashlib.sha256(data).hexdigest()


def require(value, message):
    if not value:
        raise ValueError(message)


def verify(run, output):
    run, output = Path(run).resolve(), Path(output)
    require(not output.exists(), 'Preserve prior verification')
    root = run/'virtual-geometry-v1'
    manifest = [json.loads(line) for line in (root/'manifest.jsonl').read_text().splitlines()]
    source = Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    for item in manifest:
        with (source/item['source']).open('rb') as stream:
            require(hashlib.file_digest(stream, 'sha256').hexdigest() == item['sha256'], 'Installed source hash changed')
        require((source/item['source']).stat().st_size == item['size'], 'Source length changed')
    index = (source/'system/vg/static.vgeo_idx').read_bytes()
    metadata_bytes = (root/'metadata.json').read_bytes()
    metadata = json.loads(metadata_bytes)
    require(struct.unpack_from('<I', index)[0] == 3 and index[4] == 1, 'Unexpected index header')
    count = struct.unpack_from('<I', index, 5)[0]
    require(count == len(metadata['pages']), 'Page denominator mismatch')
    cursor = 9
    end = 0
    counts = collections.Counter()
    with (source/'system/vg/static.vgeo').open('rb') as stream:
        for page_id, page in enumerate(metadata['pages']):
            require(page_id == page['index'] and cursor == page['index_offset'], 'Index ordinal/offset mismatch')
            offset, crc, records = struct.unpack_from('<QIH', index, cursor)
            cursor += 14
            require((offset, crc, records) == (page['payload_offset'], int(page['crc32_hex'], 16), page['record_count']), 'Raw page fields mismatch')
            if not records:
                require(page['packed_bytes'] == 0 and page['index_end'] == cursor, 'Empty page mismatch')
                counts['empty_pages'] += 1
                continue
            size = struct.unpack_from('<H', index, cursor)[0]
            cursor += 2
            usage = index[cursor:cursor+256]
            cursor += 256
            require(size == page['packed_bytes'] and offset == end, 'Packed length or contiguity mismatch')
            require(usage.hex() == page['usage_bits_hex'] and sum(b.bit_count() for b in usage) == records, 'Usage population mismatch')
            require(cursor == page['index_end'], 'Page boundary mismatch')
            stream.seek(offset)
            packed = stream.read(size)
            require(sha(packed) == page['packed_sha256'], 'Packed source digest mismatch')
            require((root/page['packed_file']).read_bytes() == packed, 'Saved packed bytes mismatch')
            full = (root/page['decoded_file']).read_bytes()
            stride = 23 if packed[0] == 0 else 27 if packed[0] == 1 else 0
            require(stride != 0 and stride == page['record_stride'], 'Page stride mismatch')
            body = full[:records*stride]
            require(len(body) == page['declared_bytes'] == records*stride, 'Decoded record length mismatch')
            require(zlib.crc32(body) == crc and sha(body) == page['body_sha256'], 'Decoded CRC/body digest mismatch')
            require(sha(full) == page['full_decoded_sha256'] and len(full) == page['compression']['decoded_bytes'], 'Full decode digest/size mismatch')
            surplus = full[len(body):]
            require(surplus.hex() == page['compression']['surplus_bytes_hex'], 'Preserved surplus mismatch')
            end += size
            counts['crc_verified_pages'] += 1
            counts['raw_records'] += records
            counts['full_decoded_bytes'] += len(full)
            counts['pages_with_preserved_surplus'] += bool(surplus)
            counts['stride_'+str(stride)] += 1
    references = struct.unpack_from('<I', index, cursor)[0]
    cursor += 4
    require(references == len(metadata['references']), 'Reference denominator mismatch')
    for ordinal, reference in enumerate(metadata['references']):
        require(reference == dict(index=ordinal, offset=cursor, raw_words=list(struct.unpack_from('<III', index, cursor))), 'Reference words mismatch')
        cursor += 12
    require(cursor == len(index) and end == (source/'system/vg/static.vgeo').stat().st_size, 'EOF mismatch')
    checks = {}
    for name in ('virtual-geometry-v1/search.sqlite', 'assets-v7.sqlite'):
        with sqlite3.connect(f'{(run/name).as_uri()}?mode=ro', uri=True) as db:
            integrity = db.execute('PRAGMA integrity_check').fetchall()
            require(integrity == [('ok',)], 'SQLite integrity failure')
            checks[name] = integrity
            if name == 'assets-v7.sqlite':
                indexed = db.execute("SELECT count(*) FROM contained WHERE kind='VIRTUAL_GEOMETRY_PAGE'").fetchone()[0]
                require(indexed == counts['crc_verified_pages'], 'Contained page denominator mismatch')
    summary = json.loads((root/'summary.json').read_text())
    for name in ('crc_verified_pages', 'raw_records', 'empty_pages', 'pages_with_preserved_surplus', 'stride_23', 'stride_27'):
        require(counts[name] == summary['counts'][name], 'Summary count mismatch: '+name)
    require(counts['full_decoded_bytes'] == summary['full_decoded_bytes'], 'Summary decoded byte count mismatch')
    report = dict(status='VERIFIED', sources=manifest, metadata_sha256=sha(metadata_bytes),
                  counts=dict(counts), reference_records=references, sqlite_integrity=checks,
                  independent_check='Raw index/data reread, all saved payload hashes and native CRC fields; decoder not rerun',
                  record_semantics_verified=False, collision_or_rendering_verified=False,
                  all_game_information_recovered=False)
    with output.open('x', encoding='utf-8') as dest:
        json.dump(report, dest, indent=2)
    return report


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run'); parser.add_argument('output')
    args = parser.parse_args()
    result = verify(args.run, args.output)
    print(json.dumps(dict(status=result['status'], counts=result['counts'], reference_records=result['reference_records']), indent=2))

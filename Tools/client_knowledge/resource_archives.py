"""Read-only bounded extraction of observed LPSF/AFACE, inspector DataPack and node forests."""
import argparse
import collections
import hashlib
import json
from pathlib import Path
import sqlite3
import struct
import zlib

try:
    from .corpus import decode_source
    from .opaque_asset_index import MARKER
except ImportError:
    from corpus import decode_source
    from opaque_asset_index import MARKER


def digest(data):
    return hashlib.sha256(data).hexdigest()


def words(data, offset, count):
    if offset < 0 or count < 0 or offset + count * 4 > len(data):
        raise ValueError('Truncated uint32 fields')
    return struct.unpack_from('<' + 'I' * count, data, offset)


def datapack_v4(data):
    version, count = words(data, 0, 2)
    if version != 4 or len(data) < 9 or data[8] not in (0, 1, 2):
        raise ValueError('Unsupported DataPack header')
    table_end = 9 + (count + 1) * 6
    if table_end > len(data):
        raise ValueError('Truncated DataPack directory')
    entries = list(struct.iter_unpack('<HI', data[9:table_end]))
    if entries[0][1] != table_end or entries[-1] != (0, len(data)):
        raise ValueError('DataPack directory/data/EOF boundary mismatch')
    result = []; previous_id = -1
    for index, (identifier, offset) in enumerate(entries[:-1]):
        end = entries[index + 1][1]
        if identifier <= previous_id or not table_end <= offset <= end <= len(data):
            raise ValueError('DataPack duplicate/unsorted id or invalid resource bounds')
        result.append(dict(resource_id=identifier, offset=offset, size=end-offset,
                           sha256=digest(memoryview(data)[offset:end])))
        previous_id = identifier
    return dict(version=version, encoding=data[8], entries=result, consumed_bytes=len(data),
                format_reference='https://raw.githubusercontent.com/chromium/chromium/main/tools/grit/grit/format/data_pack.py')


def inspector_names(data, resource_ids):
    length, kind, version, count = words(data, 0, 4)
    if length != len(data)-4 or (kind, version) != (7, 1) or count != len(resource_ids):
        raise ValueError('Inspector name map header/count mismatch')
    cursor = 16; names = []; seen = set(); seen_names = set()
    for _ in range(count):
        characters, = words(data, cursor, 1); cursor += 4
        end = cursor + characters * 2
        if end > len(data):
            raise ValueError('Truncated inspector resource name')
        name = data[cursor:end].decode('utf-16le')
        cursor = (end + 3) & ~3
        kind, identifier = words(data, cursor, 2); cursor += 8
        if kind != 3 or identifier not in resource_ids or identifier in seen or name in seen_names:
            raise ValueError('Invalid/duplicate inspector resource mapping')
        seen.add(identifier); seen_names.add(name)
        names.append(dict(name=name, resource_id=identifier))
    if cursor != len(data):
        raise ValueError('Trailing inspector name map bytes')
    return dict(names=names, consumed_bytes=cursor,
                provenance='Observed UTF16LE character counts, four-byte alignment and uint32 resource IDs; exact EOF and bijection verified')


def lpf_directory(data):
    if len(data) < 16 or data[:4] != b'LPSF':
        raise ValueError('Invalid LPSF header')
    count, = words(data, 12, 1)
    end = 16 + count * 8
    if end > len(data):
        raise ValueError('Truncated LPSF directory')
    entries = []; cursor = end; seen = set()
    for identifier, size in struct.iter_unpack('<II', data[16:end]):
        if identifier in seen or cursor + size > len(data):
            raise ValueError('Duplicate LPSF dialog identifier or out-of-bounds payload')
        entries.append(dict(dialog_identifier=identifier, offset=cursor, size=size,
                            sha256=digest(memoryview(data)[cursor:cursor+size])))
        seen.add(identifier); cursor += size
    if cursor != len(data):
        raise ValueError('LPSF lengths do not consume exact EOF')
    return dict(header_words_hex=data[4:12].hex(), entries=entries, consumed_bytes=cursor,
                reader_function='014db200', native_function_semantics_inferred=True)


def strict_zlib(data, declared_size, maximum):
    if not 0 <= declared_size <= maximum:
        raise ValueError('Declared decompression size exceeds configured bound')
    decoder = zlib.decompressobj()
    try:
        output = decoder.decompress(data, declared_size + 1)
    except zlib.error as error:
        raise ValueError('Invalid zlib stream: ' + str(error)) from error
    if len(output) != declared_size or not decoder.eof or decoder.unused_data or decoder.unconsumed_tail:
        raise ValueError('Compressed stream size/EOF/trailing bytes mismatch')
    return output


def decode_aface(data, max_decoded_bytes=64*1024*1024):
    if len(data) < 13 or data[:5] != b'AFACE':
        raise ValueError('Invalid AFACE signature')
    version, size = words(data, 5, 2)
    if version != 100:
        raise ValueError('Unsupported AFACE version')
    decoded = strict_zlib(data[13:], size, max_decoded_bytes)
    cursor = 0; layers = []
    while cursor < len(decoded):
        start = cursor
        if decoded[cursor:cursor+8] != MARKER:
            raise ValueError('Unsupported compact/invalid AFACE node header')
        identifier, length = words(decoded, cursor+8, 2); cursor += 16
        end = cursor + length
        if end > len(decoded):
            raise ValueError('AFACE layer exceeds decoded payload')
        layer = dict(node_id=identifier, offset=start, payload_offset=cursor, payload_bytes=length,
                     payload_sha256=digest(memoryview(decoded)[cursor:end]))
        payload = decoded[cursor:end]
        if identifier == 0x10000:
            count, word_1, word_2, word_3 = words(payload, 0, 4)
            if count > (len(payload)-16)//4:
                raise ValueError('AFACE track count exceeds payload bound')
            tracks = []; position = 16
            for index in range(count):
                key_count, = words(payload, position, 1); position += 4
                if key_count > (len(payload)-position)//8:
                    raise ValueError('AFACE key count exceeds payload bound')
                keys = []
                for _ in range(key_count):
                    value_bits, other = words(payload, position, 2)
                    value = struct.unpack_from('<f', payload, position)[0]
                    keys.append(dict(value_float=value if abs(value) < float('inf') else None,
                                     value_bits_hex=f'{value_bits:08x}', word_1_uint32=other))
                    position += 8
                tracks.append(dict(track_index=index, key_count=key_count, keys=keys))
            if position != len(payload):
                raise ValueError('AFACE lipsync layer has unconsumed bytes')
            layer.update(kind='LIPSYNC_SERIALIZED_TRACKS', track_count=count, header_words=[word_1, word_2, word_3],
                         tracks=tracks, reader_function='00fae080', writer_function='00fadfb0')
        elif identifier == 0x20000:
            count, = words(payload, 0, 1); position = 4; events = []
            if count > (len(payload)-4)//12:
                raise ValueError('AFACE event count exceeds payload bound')
            for _ in range(count):
                word_0, word_1, length = words(payload, position, 3); position += 12
                if position + length > len(payload):
                    raise ValueError('AFACE event string exceeds payload bound')
                raw = payload[position:position+length]; position += length
                try: text = raw.decode('utf-8')
                except UnicodeError: text = None
                events.append(dict(words=[word_0, word_1], text_bytes_hex=raw.hex(), text_utf8=text))
            if position != len(payload):
                raise ValueError('AFACE events layer has unconsumed bytes')
            layer.update(kind='EVENT_SERIALIZED_RECORDS', events=events, reader_function='00fae3a0', writer_function='00fae290')
        else:
            layer['kind'] = 'UNKNOWN_LAYER_PRESERVED'
        layers.append(layer); cursor = end
    return decoded, dict(version=version, decoded_bytes=len(decoded), decoded_sha256=digest(decoded),
                         layers=layers, consumed_decoded_bytes=cursor, reader_function='00faeff0',
                         semantic_relationships_verified=False,
                         key_word_meanings='Raw float/uint32 layout recovered; track identity, interpolation, time units and game relationships unverified')


def node_forest(data, start):
    if not 0 <= start <= len(data):
        raise ValueError('Invalid node forest start')
    nodes = []; rejected = []; stack = []; cursor = start
    while (cursor := data.find(MARKER, cursor)) >= 0:
        if cursor+16 > len(data):
            rejected.append(dict(offset=cursor, reason='truncated_candidate_header')); break
        identifier, length = words(data, cursor+8, 2); end = cursor+16+length
        while stack and cursor >= nodes[stack[-1]]['end_offset']: stack.pop()
        if end > len(data) or (stack and end > nodes[stack[-1]]['end_offset']):
            rejected.append(dict(offset=cursor, reason='candidate_interval_exceeds_file_or_parent'))
            cursor += 8; continue
        parent = stack[-1] if stack else None
        node = dict(index=len(nodes), offset=cursor, node_id=identifier, payload_offset=cursor+16,
                    payload_bytes=length, end_offset=end, parent_candidate=parent, child_candidates=[],
                    payload_sha256=digest(memoryview(data)[cursor+16:end]), unclassified_ranges=[])
        if parent is not None: nodes[parent]['child_candidates'].append(len(nodes))
        nodes.append(node); stack.append(len(nodes)-1); cursor += 8
    roots = [node['index'] for node in nodes if node['parent_candidate'] is None]
    file_gaps = []; cursor = start
    for index in roots:
        node = nodes[index]
        if node['offset'] > cursor: file_gaps.append(dict(offset=cursor, length=node['offset']-cursor))
        cursor = node['end_offset']
    if cursor < len(data): file_gaps.append(dict(offset=cursor, length=len(data)-cursor))
    for node in nodes:
        cursor = node['payload_offset']
        for index in node['child_candidates']:
            child = nodes[index]
            if child['offset'] > cursor: node['unclassified_ranges'].append(dict(offset=cursor, length=child['offset']-cursor))
            cursor = child['end_offset']
        if cursor < node['end_offset']: node['unclassified_ranges'].append(dict(offset=cursor, length=node['end_offset']-cursor))
    return dict(nodes=nodes, root_candidates=roots, rejected_candidates=rejected,
                unclassified_file_ranges=file_gaps, payload_semantics_decoded=False,
                provenance='Observed exact marker/id/length and bounded containment only; incidental markers remain possible')


def build(run, output):
    run, output = Path(run), Path(output); output.mkdir(parents=True, exist_ok=False)
    root = Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    (output/'blobs').mkdir(); (output/'decoded').mkdir(); (output/'metadata').mkdir()
    inventory = [json.loads(line) for line in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines()]
    chosen = [r for r in inventory if r['source'].startswith('system/') and
              (Path(r['source']).suffix.lower() in ('.lpf', '.bnv', '.sczone') or r['source']=='system/bin/inspector.pak')]
    db = sqlite3.connect(output/'search.sqlite')
    db.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED,sha256 UNINDEXED,kind UNINDEXED,content)')
    counts = collections.Counter(); entry_counts = collections.Counter(); unique_payloads = {}; failures = []; decoded_bytes = 0
    def store(folder, sha, extension, data):
        path = output/folder/(sha+extension)
        if not path.exists(): path.write_bytes(data)
        return str(path.relative_to(output))
    try:
        with (output/'manifest.jsonl').open('x', encoding='utf-8') as manifest:
            for row in chosen:
                data = (root/row['source']).read_bytes()
                if digest(data) != row['sha256']: raise ValueError('Source changed since inventory')
                record = {k: row[k] for k in ('source', 'sha256', 'size')}
                suffix = Path(row['source']).suffix.lower()
                if suffix == '.lpf':
                    report = lpf_directory(data)
                    for entry in report['entries']:
                        blob = data[entry['offset']:entry['offset']+entry['size']]; sha = entry['sha256']
                        if sha not in unique_payloads:
                            extra = dict(blob_file=store('blobs', sha, '.aface', blob))
                            try:
                                decoded, details = decode_aface(blob); decoded_bytes += len(decoded)
                                extra.update(status='AFACE_SERIALIZED_LAYOUT', decoded_file=store('decoded', details['decoded_sha256'], '.bin', decoded),
                                             decoded_sha256=details['decoded_sha256'], decoded_bytes=len(decoded),
                                             metadata_file=store('metadata', sha, '.aface.json', json.dumps(details, separators=(',', ':')).encode()))
                            except (ValueError, UnicodeError, struct.error) as error:
                                extra.update(status='AFACE_DECODE_FAILED_PRESERVED', error=str(error))
                                failures.append(dict(payload_sha256=sha, error=str(error)))
                            unique_payloads[sha] = extra
                        entry.update(unique_payloads[sha]); entry_counts['lpf_entries'] += 1
                    record['status'] = 'LPSF_DIRECTORY_AND_AFACES'
                elif suffix == '.pak':
                    report = datapack_v4(data)
                    zero = next(e for e in report['entries'] if e['resource_id']==0)
                    names = inspector_names(data[zero['offset']:zero['offset']+zero['size']], {e['resource_id'] for e in report['entries'] if e['resource_id']!=0})
                    named = {e['resource_id']:e['name'] for e in names['names']}; report['name_map'] = names
                    for entry in report['entries']:
                        blob = data[entry['offset']:entry['offset']+entry['size']]
                        entry['logical_name'] = named.get(entry['resource_id'])
                        entry['blob_file'] = store('blobs', entry['sha256'], '.resource', blob)
                        status, text = decode_source(blob); entry['text_status'] = status
                        if text is not None:
                            db.execute('INSERT INTO documents VALUES(?,?,?,?)',
                                       (row['source']+'#'+str(entry['resource_id'])+'/'+str(entry['logical_name']), row['sha256'], 'PACKED_INSPECTOR_TEXT', text))
                            entry_counts['inspector_text'] += 1
                        elif blob.startswith(b'\x89PNG\r\n\x1a\n'):
                            entry['png_width'], entry['png_height'] = struct.unpack_from('>II', blob, 16)
                            entry_counts['inspector_png'] += 1
                        elif blob.startswith((b'GIF87a', b'GIF89a')): entry_counts['inspector_gif'] += 1
                        entry_counts['inspector_resources'] += 1
                    record['status'] = 'INSPECTOR_RESOURCES_AND_NAMES_EXTRACTED'
                else:
                    start = 0
                    if suffix == '.sczone':
                        if data[:8] != b'SCZN\x01\x00\x00\x00': raise ValueError('Unsupported SCZN header')
                        start = 8
                    elif data[:8] != MARKER: raise ValueError('Unsupported BNV root marker')
                    report = node_forest(data, start); record['status'] = 'NODE_FOREST_CANDIDATES'
                    entry_counts['node_candidates'] += len(report['nodes'])
                    entry_counts['rejected_node_candidates'] += len(report['rejected_candidates'])
                report_file = store('metadata', row['sha256'], '.container.json', json.dumps(report, separators=(',', ':')).encode())
                record.update(metadata_file=report_file, payload_semantics_fully_verified=False)
                if 'entries' in report: record['entries'] = len(report['entries'])
                db.execute('INSERT INTO documents VALUES(?,?,?,?)', (row['source'], row['sha256'], record['status'], json.dumps(report)))
                manifest.write(json.dumps(record)+'\n'); counts[record['status']] += 1; db.commit()
                print('EXTRACTED '+row['source'], flush=True)
        integrity = db.execute('PRAGMA integrity_check').fetchall()
        if integrity != [('ok',)]: raise ValueError('Archive search integrity failed')
        summary = dict(files=len(chosen), statuses=dict(counts), counts=dict(entry_counts),
                       unique_aface_payloads=len(unique_payloads), unique_decoded_bytes=decoded_bytes,
                       failed_aface_payloads=failures, sqlite_integrity=integrity,
                       all_game_information_recovered=False, runtime_animation_verified=False)
        (output/'summary.json').write_text(json.dumps(summary, indent=2), encoding='utf-8')
        return summary
    finally: db.close()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run'); parser.add_argument('output'); args = parser.parse_args()
    print(json.dumps(build(args.run, args.output), indent=2))

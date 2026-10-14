"""Read-only client inventory, exact text extraction and local searchable provenance."""
import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import sqlite3
import pefile

TEXT_SUFFIXES = {'.lua', '.xml', '.json', '.con', '.ini', '.cfg', '.txt', '.hlsl', '.glsl', '.fx', '.vsh', '.fsh', '.pfx', '.mtl', '.shdmod', '.r5a', '.srt'}

def decode_source(data):
    if data.startswith((b'\x1bLua', b'\x1bLJ')):
        return 'BYTECODE_NOT_DECOMPILED', None
    try:
        text = data.decode('utf-16' if data.startswith((b'\xff\xfe', b'\xfe\xff')) else 'utf-8-sig')
    except UnicodeError:
        try:
            text = data.decode('cp1252')
        except UnicodeError:
            return 'ENCODING_UNRESOLVED', None
        status = 'TEXT_CP1252_UNVERIFIED'
    else:
        status = 'TEXT_EXTRACTED'
    if any(ord(c) < 32 and c not in '\r\n\t' for c in text):
        return 'BINARY_NOT_DECODED', None
    return status, text

def pe_metadata(path):
    pe = pefile.PE(str(path))
    result = {'machine': pe.FILE_HEADER.Machine, 'image_base': pe.OPTIONAL_HEADER.ImageBase,
              'entry_rva': pe.OPTIONAL_HEADER.AddressOfEntryPoint,
              'managed': bool(pe.OPTIONAL_HEADER.DATA_DIRECTORY[14].VirtualAddress),
              'sections': [{'name': s.Name.rstrip(b'\x00').decode('ascii', 'replace'),
                            'rva': s.VirtualAddress, 'raw_offset': s.PointerToRawData,
                            'raw_size': s.SizeOfRawData} for s in pe.sections],
              'imports': [], 'exports': []}
    for module in getattr(pe, 'DIRECTORY_ENTRY_IMPORT', []):
        result['imports'].append({'dll': module.dll.decode('ascii', 'replace'),
            'symbols': [{'name': i.name.decode('ascii', 'replace') if i.name else None,
                         'ordinal': i.ordinal, 'iat_va': i.address} for i in module.imports]})
    for symbol in getattr(getattr(pe, 'DIRECTORY_ENTRY_EXPORT', None), 'symbols', []):
        result['exports'].append({'name': symbol.name.decode('ascii', 'replace') if symbol.name else None,
                                 'ordinal': symbol.ordinal, 'rva': symbol.address})
    pe.close()
    return result

def build(client_root, output):
    root, out = Path(client_root).resolve(strict=True), Path(output).resolve()
    if out.is_relative_to(root):
        raise ValueError('output must be outside the installed client')
    out.mkdir(parents=True, exist_ok=False)
    connection = sqlite3.connect(out/'knowledge.sqlite')
    connection.execute('CREATE TABLE assets(source TEXT PRIMARY KEY, size INTEGER, sha256 TEXT, status TEXT)')
    connection.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED, sha256 UNINDEXED, kind UNINDEXED, content)')
    counts, total_bytes = Counter(), 0
    try:
        with (out/'manifest.jsonl').open('w', encoding='utf-8') as manifest:
            for directory, dirs, names in os.walk(root, followlinks=False):
                dirs.sort()
                for name in sorted(names):
                    path = Path(directory)/name
                    relative = path.relative_to(root).as_posix()
                    if path.is_symlink() or not path.resolve().is_relative_to(root):
                        record = {'source': relative, 'status': 'LINK_EXCLUDED', 'size': None, 'sha256': None}
                        counts[record['status']] += 1
                        manifest.write(json.dumps(record)+'\n')
                        continue
                    stat_before = path.stat()
                    with path.open('rb') as stream:
                        digest = hashlib.file_digest(stream, 'sha256').hexdigest()
                    stat_after = path.stat()
                    if (stat_before.st_size, stat_before.st_mtime_ns) != (stat_after.st_size, stat_after.st_mtime_ns):
                        raise RuntimeError(f'source changed while hashing: {relative}')
                    status = 'INVENTORIED_BINARY_NOT_DECODED'
                    if relative.startswith('system/') and path.suffix.lower() in TEXT_SUFFIXES:
                        status, text = decode_source(path.read_bytes())
                        dest = out/'text'/relative
                        dest.parent.mkdir(parents=True, exist_ok=True)
                        shutil.copyfile(path, dest)
                        if text is not None:
                            connection.execute('INSERT INTO documents VALUES(?,?,?,?)', (relative, digest, 'CLIENT_TEXT', text))
                    elif path.suffix.lower() in {'.exe', '.dll'} or '.exe.pre_' in name:
                        try:
                            metadata = pe_metadata(path)
                            data = path.read_bytes()
                            strings = []
                            for encoding, pattern in [('ASCII', rb'[ -~]{6,}'), ('UTF16LE_ASCII', rb'(?:[ -~]\x00){6,}')]:
                                for match in re.finditer(pattern, data):
                                    text = match[0].decode('ascii' if encoding == 'ASCII' else 'utf-16le')
                                    strings.append(f'0x{match.start():x}\t{encoding}\t{text}')
                            metadata['strings_encoding_scope'] = 'ASCII and ASCII-character UTF16LE; other encodings unresolved'
                            dest = out/'pe'/relative
                            dest.parent.mkdir(parents=True, exist_ok=True)
                            dest.with_name(dest.name+'.json').write_text(json.dumps(metadata, indent=2), encoding='utf-8')
                            string_text = '\n'.join(strings)
                            dest.with_name(dest.name+'.strings.tsv').write_text('file_offset\tencoding\ttext\n'+string_text, encoding='utf-8')
                            connection.execute('INSERT INTO documents VALUES(?,?,?,?)', (relative, digest, 'PE_STRINGS', string_text))
                            connection.execute('INSERT INTO documents VALUES(?,?,?,?)', (relative, digest, 'PE_METADATA', json.dumps(metadata)))
                            status = 'PE_INDEXED_DECOMPILATION_PENDING' if not metadata['managed'] else 'MANAGED_IL_DECOMPILATION_PENDING'
                        except pefile.PEFormatError as error:
                            status = 'PE_PARSE_FAILED'
                            print(f'{relative}: {error}', flush=True)
                    record = {'source': relative, 'size': stat_after.st_size, 'sha256': digest, 'status': status}
                    counts[status] += 1
                    total_bytes += stat_after.st_size
                    manifest.write(json.dumps(record)+'\n')
                    connection.execute('INSERT INTO assets VALUES(?,?,?,?)', (relative, stat_after.st_size, digest, status))
                    if sum(counts.values()) % 500 == 0:
                        connection.commit()
                        print(f'Inventoried {sum(counts.values())} files', flush=True)
        connection.commit()
        summary = {'source_root': str(root), 'files': sum(counts.values()), 'bytes': total_bytes,
                   'statuses': dict(counts), 'all_game_information_recovered': False,
                   'installed_modifications_may_be_present': True,
                   'native_decompilation_separate': True, 'asset_binary_decoding_complete': False}
        (out/'summary.json').write_text(json.dumps(summary, indent=2), encoding='utf-8')
        return summary
    finally:
        connection.close()

def search(database, query, limit=20):
    if not 1 <= limit <= 1000:
        raise ValueError('invalid result limit')
    connection = sqlite3.connect(f'{Path(database).resolve().as_uri()}?mode=ro', uri=True)
    try:
        rows = connection.execute('SELECT source,sha256,kind,snippet(documents,3,\'[\',\']\',\'…\',32) FROM documents WHERE documents MATCH ? ORDER BY CASE WHEN source LIKE \'system/%\' THEN 0 ELSE 1 END,bm25(documents) LIMIT ?', (query, limit))
        return [dict(zip(('source', 'sha256', 'kind', 'excerpt'), r)) for r in rows]
    finally:
        connection.close()

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='command', required=True)
    extract = sub.add_parser('build')
    extract.add_argument('client_root'); extract.add_argument('output')
    lookup = sub.add_parser('search')
    lookup.add_argument('database'); lookup.add_argument('query'); lookup.add_argument('--limit', type=int, default=20)
    args = parser.parse_args()
    print(json.dumps(build(args.client_root, args.output) if args.command == 'build' else search(args.database, args.query, args.limit), indent=2))

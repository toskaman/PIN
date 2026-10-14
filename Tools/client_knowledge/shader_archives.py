"""Extract version22 shader cache layouts and disassemble bytecode through Windows D3DCompiler."""
import argparse
import collections
import ctypes
import json
import os
from pathlib import Path
import sqlite3
import struct

try:
    from .resource_archives import digest, words
except ImportError:
    from resource_archives import digest, words


def parse(data):
    version,=words(data, 0, 1)
    if version!=22: raise ValueError('Unsupported shader cache version')
    cursor=4; shaders=[]; keys=[set(), set()]; groups=[]
    for group in range(2):
        count,=words(data, cursor, 1); cursor+=4
        if count>(len(data)-cursor)//13: raise ValueError('Shader record count exceeds file bound')
        for _ in range(count):
            start=cursor
            if cursor+12>len(data): raise ValueError('Truncated shader record')
            key, size=struct.unpack_from('<QI', data, cursor); cursor+=12; end=cursor+size
            if size<5 or end>len(data): raise ValueError('Shader payload exceeds file')
            key_hex=f'{key:016x}'
            if key_hex in keys[group]: raise ValueError('Duplicate shader key within stage')
            keys[group].add(key_hex)
            dependencies=data[cursor]; cursor+=1
            if cursor+dependencies*8+4>end: raise ValueError('Shader dependencies exceed record')
            dependency_keys=[f'{struct.unpack_from("<Q", data, cursor+8*i)[0]:016x}' for i in range(dependencies)]
            cursor+=dependencies*8; bytecode_size,=words(data, cursor, 1); cursor+=4
            if cursor+bytecode_size!=end or bytecode_size<8 or bytecode_size%4:
                raise ValueError('Shader bytecode length differs from bounded record')
            token,=words(data, cursor, 1); signature=token>>16
            stage='vertex' if signature==0xfffe else 'pixel' if signature==0xffff else 'unknown'
            shaders.append(dict(group=group, stage=stage, key_hex=key_hex, record_offset=start,
                                record_end=end, dependencies_hex=dependency_keys, bytecode_offset=cursor,
                                bytecode_size=bytecode_size, sha256=digest(memoryview(data)[cursor:end]),
                                shader_version_hex=f'{token:08x}', end_token_hex=data[end-4:end].hex()))
            cursor=end
        groups.append(count)
    named=[]; unresolved=[]; metadata_group=0
    while cursor<len(data):
        if metadata_group>=2: raise ValueError('Unexpected extra shader metadata section')
        count,=words(data, cursor, 1); cursor+=4
        if count>(len(data)-cursor)//13: raise ValueError('Named shader count exceeds file bound')
        for _ in range(count):
            start=cursor; end=data.find(b'\0', cursor)
            if end<0 or end-cursor>4096: raise ValueError('Missing/oversized shader name terminator')
            name=data[cursor:end].decode('utf-8'); cursor=end+1
            if cursor+12>len(data): raise ValueError('Truncated named shader header')
            key, variants=struct.unpack_from('<QI', data, cursor); cursor+=12
            if variants>(len(data)-cursor)//20: raise ValueError('Shader variant count exceeds file bound')
            items=[]
            for _ in range(variants):
                flags, vertex, pixel=struct.unpack_from('<IQQ', data, cursor); cursor+=20
                vertex_hex=f'{vertex:016x}'; pixel_hex=f'{pixel:016x}'
                items.append(dict(flags_hex=f'{flags:08x}', vertex_key_hex=vertex_hex, pixel_key_hex=pixel_hex))
                for stage, identifier, group in [('vertex', vertex_hex, 0), ('pixel', pixel_hex, 1)]:
                    if identifier not in keys[group]: unresolved.append(dict(name=name, stage=stage, key_hex=identifier))
            named.append(dict(metadata_group=metadata_group, name=name, key_hex=f'{key:016x}',
                              offset=start, end_offset=cursor, variants=items))
        metadata_group+=1
    return dict(version=version, stage_group_counts=groups, shaders=shaders, named_sets=named,
                unresolved_variant_references=unresolved, consumed_bytes=cursor,
                reader_function='013cf150', shader_record_reader='013d0270', original_hlsl_recovered=False,
                variant_flag_semantics_verified=False)


class WindowsDisassembler:
    def __init__(self):
        if os.name!='nt': raise OSError('Windows D3DCompiler required')
        self.path=Path(os.environ['SystemRoot'])/'System32/D3DCompiler_47.dll'
        self.dll=ctypes.WinDLL(str(self.path))
        self.call=self.dll.D3DDisassemble
        self.call.argtypes=[ctypes.c_void_p, ctypes.c_size_t, ctypes.c_uint32, ctypes.c_char_p,
                            ctypes.POINTER(ctypes.c_void_p)]
        self.call.restype=ctypes.c_int32
        self.provenance=dict(path=str(self.path), sha256=digest(self.path.read_bytes()),
                             flags=0x26, reference='https://learn.microsoft.com/en-us/windows/win32/api/d3dcompiler/nf-d3dcompiler-d3ddisassemble')

    def disassemble(self, data):
        buffer=ctypes.create_string_buffer(data); blob=ctypes.c_void_p()
        result=self.call(buffer, len(data), 0x26, None, ctypes.byref(blob))
        if result<0 or not blob.value: raise ValueError(f'D3DDisassemble failed HRESULT 0x{result & 0xffffffff:08x}')
        vtable=ctypes.cast(blob, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
        get_pointer=ctypes.WINFUNCTYPE(ctypes.c_void_p, ctypes.c_void_p)(vtable[3])
        get_size=ctypes.WINFUNCTYPE(ctypes.c_size_t, ctypes.c_void_p)(vtable[4])
        release=ctypes.WINFUNCTYPE(ctypes.c_uint32, ctypes.c_void_p)(vtable[2])
        try:
            size=get_size(blob)
            if size>64*1024*1024: raise ValueError('Shader assembly output exceeds bound')
            return ctypes.string_at(get_pointer(blob), size)
        finally: release(blob)


def build(run, output):
    run, output=Path(run), Path(output); output.mkdir(parents=True, exist_ok=False)
    (output/'bytecode').mkdir(); (output/'assembly').mkdir()
    root=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    source='system/shaders/cache/precompiled.shdpak'
    row=next(json.loads(line) for line in (run/'corpus-expanded/manifest.jsonl').read_text().splitlines()
             if json.loads(line)['source']==source)
    data=(root/source).read_bytes()
    if digest(data)!=row['sha256']: raise ValueError('Shader cache changed since inventory')
    report=parse(data); disassembler=WindowsDisassembler(); failed=[]; counts=collections.Counter(); cache={}
    db=sqlite3.connect(output/'search.sqlite')
    db.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED,sha256 UNINDEXED,kind UNINDEXED,content)')
    try:
        for index, shader in enumerate(report['shaders']):
            sha=shader['sha256']; code=data[shader['bytecode_offset']:shader['bytecode_offset']+shader['bytecode_size']]
            path=output/'bytecode'/(sha+'.bin')
            if not path.exists(): path.write_bytes(code)
            shader['bytecode_file']=str(path.relative_to(output))
            if sha not in cache:
                extra={}
                try:
                    assembly=disassembler.disassemble(code); path=output/'assembly'/(sha+'.asm')
                    path.write_bytes(assembly); text=assembly.rstrip(b'\0').decode('utf-8')
                    extra.update(status='D3D_BYTECODE_DISASSEMBLED', assembly_file=str(path.relative_to(output)),
                                 assembly_sha256=digest(assembly), original_hlsl_recovered=False)
                    db.execute('INSERT INTO documents VALUES(?,?,?,?)',
                               (source+'#bytecode/'+sha, row['sha256'], 'SHADER_ASSEMBLY', text))
                except (ValueError, OSError, UnicodeError) as error:
                    extra.update(status='BYTECODE_PRESERVED_DISASSEMBLY_FAILED', error=str(error)); failed.append(dict(sha256=sha, error=str(error)))
                cache[sha]=extra
            shader.update(cache[sha]); counts[shader['status']]+=1
            if index%500==0: db.commit(); print('SHADERS '+str(index), flush=True)
        for named in report['named_sets']:
            db.execute('INSERT INTO documents VALUES(?,?,?,?)',
                       (source+'#'+named['name'], row['sha256'], 'SHADER_NAMED_VARIANTS', json.dumps(named)))
        db.commit(); integrity=db.execute('PRAGMA integrity_check').fetchall()
        if integrity!=[('ok',)]: raise ValueError('Shader search index integrity failed')
        (output/'metadata.json').write_text(json.dumps(report, separators=(',', ':')), encoding='utf-8')
        record={k:row[k] for k in ('source', 'sha256', 'size')}
        record.update(status='SHADER_CACHE_LAYOUT_AND_BYTECODE', metadata_file='metadata.json',
                      original_hlsl_recovered=False)
        (output/'manifest.jsonl').write_text(json.dumps(record)+'\n', encoding='utf-8')
        summary=dict(shaders=len(report['shaders']), stage_group_counts=report['stage_group_counts'],
                     unique_bytecode_hashes=len(cache), statuses=dict(counts), named_sets=len(report['named_sets']),
                     named_variants=sum(len(n['variants']) for n in report['named_sets']),
                     unresolved_variant_references=len(report['unresolved_variant_references']), failures=failed,
                     disassembler=disassembler.provenance, sqlite_integrity=integrity,
                     all_game_information_recovered=False, original_hlsl_recovered=False)
        (output/'summary.json').write_text(json.dumps(summary, indent=2), encoding='utf-8'); return summary
    finally: db.close()


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__); parser.add_argument('run'); parser.add_argument('output')
    args=parser.parse_args(); print(json.dumps(build(args.run, args.output), indent=2))

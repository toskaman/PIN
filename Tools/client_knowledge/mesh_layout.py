"""Read known bMesh32 layout, preserving raw attributes and explicit semantic gaps."""
import argparse
import collections
import hashlib
import json
import math
from pathlib import Path
import struct


class Reader:
    def __init__(self, data):
        self.data = data
        self.offset = 0
        self.nonfinite_sections = []
        self.nonfinite_values = 0

    def raw(self, size):
        if size < 0 or self.offset+size > len(self.data):
            raise ValueError('Truncated or oversized bMesh section')
        result = self.data[self.offset:self.offset+size]
        self.offset += size
        return result

    def values(self, fmt):
        return struct.unpack('<'+fmt, self.raw(struct.calcsize('<'+fmt)))

    def array(self, fmt, require_finite=False):
        count = self.values('i')[0]
        stride = struct.calcsize('<'+fmt)
        payload_offset = self.offset
        payload = self.raw(count*stride if count >= 0 else -1)
        rows = [list(row) for row in struct.iter_unpack('<'+fmt, payload)]
        bad_values = 0
        for row in rows:
            for index,value in enumerate(row):
                if isinstance(value,float) and not math.isfinite(value):
                    if require_finite:
                        raise ValueError('Non-finite bMesh geometry')
                    bad_values += 1
                    row[index] = None
        if bad_values:
            self.nonfinite_values += bad_values
            self.nonfinite_sections.append(dict(format=fmt,file_offset=payload_offset,array_count=count,
                                               nonfinite_values=bad_values,raw_hex=payload.hex(),
                                               nulls_mean_nonfinite_attributes=True))
        return rows

    def name(self, size):
        raw = self.raw(size)
        return dict(name=raw.split(b'\0',1)[0].decode('ascii',errors='replace'),
                    name_raw_hex=raw.hex())


def named_transform(row, matrices):
    raw, parent, *tail = row
    result = dict(name=raw.split(b'\0',1)[0].decode('ascii',errors='replace'),
                  name_raw_hex=raw.hex(),parent=parent)
    for index, name in enumerate(matrices):
        result[name] = tail[index*16:(index+1)*16]
    if len(tail)>16*len(matrices):
        result['flags_raw'] = tail[16*len(matrices):]
    return result


def decode(data):
    reader=Reader(data)
    if reader.raw(5)!=b'bMesh':
        raise ValueError('Not bMesh')
    version,usage=reader.values('HB')
    if version!=32:
        raise ValueError('Unsupported bMesh version')
    bounds=reader.values('6f')
    if not all(math.isfinite(value) for value in bounds):
        raise ValueError('Non-finite bMesh bounds')
    tangent_type,tangent_split=reader.values('BB')
    if tangent_split not in (0,1):
        raise ValueError('Invalid tangent split flag')
    metadata=dict(version=version,mesh_usage_raw=usage,bounds=bounds,
                  tangent_type_raw=tangent_type,tangent_split=bool(tangent_split),
                  collision_geometry_verified=False,all_asset_semantics_decoded=False)
    content=dict(vertices=reader.array('3f',require_finite=True))
    lod_count=reader.values('i')[0]
    if lod_count<0:
        raise ValueError('Negative LOD count')
    metadata['vertex_lod_count']=lod_count
    if lod_count:
        metadata.update(status='MESH_VERTEX_LOD_LAYOUT_UNKNOWN',decoded_bytes=reader.offset,
                        remaining_bytes=len(data)-reader.offset,layout_consumed_entire_file=False)
        return metadata,content
    for name,fmt in [('normals_raw','4B'),('texture_uvs','2f'),('normal_uvs','2f'),
                     ('tangents_raw','4B'),('vertex_colors_raw','I'),('face_index','I'),('faces','3I')]:
        content[name]=reader.array(fmt)
    content['face_index']=[row[0] for row in content['face_index']]
    content['vertex_colors_raw']=[row[0] for row in content['vertex_colors_raw']]
    content['bones']=[named_transform(row,['bind_matrix','inverse_bind_matrix'])
                      for row in reader.array('64si32f4B')]
    content['links']=reader.array('2I')
    content['bone_weights']=reader.array('2B')
    content['hardpoints']=[named_transform(row,['bind_matrix','inverse_bind_matrix','hp_to_bone_matrix',
                                              'normalized_bind_matrix','normalized_hp_to_bone_matrix'])
                          for row in reader.array('64si80f')]
    content['reference_mesh']=reader.name(reader.values('i')[0])
    timestamp,mesh_type=reader.values('QB')
    content['reference_mesh'].update(timestamp_raw=timestamp,mesh_type_raw=mesh_type)
    content['base_variant_diffs']=reader.array('Hee')
    content['conform_weights']=reader.array('HeHeHe')
    material_count=reader.values('i')[0]
    if material_count<0 or material_count>(len(data)-reader.offset)//20:
        raise ValueError('Invalid material count')
    content['materials']=[]
    for _ in range(material_count):
        material=reader.name(reader.values('I')[0])
        material.update(zip(('face_start','face_count','vertex_min','vertex_max'),reader.values('4I')))
        content['materials'].append(material)
    if reader.nonfinite_sections:
        content['nonfinite_attribute_sections']=reader.nonfinite_sections
    topology_valid=(all(index<len(content['vertices']) for index in content['face_index']) and
                    all(index<len(content['face_index']) for face in content['faces'] for index in face))
    if topology_valid:
        content['triangles_position_indices']=[[content['face_index'][index] for index in face]
                                                for face in content['faces']]
    metadata.update(status='MESH_LAYOUT_DECODED_SEMANTICS_PARTIAL',decoded_bytes=reader.offset,
                    remaining_bytes=len(data)-reader.offset,layout_consumed_entire_file=reader.offset==len(data),
                    topology_index_ranges_valid=topology_valid,
                    nonfinite_attribute_values=reader.nonfinite_values,
                    topology_mapping_provenance='Faces -> FaceIndex -> Vertices; range-checked inferred mapping',
                    link_weight_ranges_valid=all(start+count<=len(content['bone_weights']) for start,count in content['links']),
                    bone_weight_indices_valid=all(index<len(content['bones']) for _,index in content['bone_weights']),
                    section_counts={name:len(value) for name,value in content.items() if isinstance(value,list)})
    return metadata,content


def build(run,output):
    run,output=Path(run),Path(output)
    output.mkdir(parents=True,exist_ok=False)
    root=Path(json.loads((run/'corpus-expanded/summary.json').read_text())['source_root'])
    counts=collections.Counter();unique={};totals=collections.Counter();warnings=collections.Counter()
    provenance=run/'faufau-bmesh32.cs'
    with (run/'corpus-expanded/manifest.jsonl').open(encoding='utf-8') as source, (output/'manifest.jsonl').open('x',encoding='utf-8') as dest:
        for line in source:
            record=json.loads(line)
            if not record['source'].startswith('system/') or not record['source'].lower().endswith('.bmesh'):
                continue
            row={key:record[key] for key in ('source','sha256','size')}
            try:
                sha=record['sha256']
                if sha not in unique:
                    data=(root/record['source']).read_bytes()
                    if hashlib.sha256(data).hexdigest()!=sha:
                        raise ValueError('Source changed since inventory')
                    metadata,content=decode(data)
                    payload=json.dumps(content,separators=(',',':'),allow_nan=False).encode('utf-8')
                    payload_path=sha+'.mesh.json'
                    (output/payload_path).write_bytes(payload)
                    metadata.update(layout_file=payload_path,layout_sha256=hashlib.sha256(payload).hexdigest())
                    if metadata['remaining_bytes']:
                        tail=data[metadata['decoded_bytes']:]
                        tail_path=sha+'.opaque-tail.bin';(output/tail_path).write_bytes(tail)
                        metadata.update(opaque_tail_file=tail_path,opaque_tail_sha256=hashlib.sha256(tail).hexdigest())
                    for name in ('vertices','faces','bones','hardpoints','materials'):
                        totals[name]+=len(content.get(name,[]))
                    for flag in ('topology_index_ranges_valid','link_weight_ranges_valid','bone_weight_indices_valid','layout_consumed_entire_file'):
                        if metadata.get(flag) is False:
                            warnings[flag]+=1
                    if metadata.get('nonfinite_attribute_values',0):
                        warnings['nonfinite_attributes_present']+=1
                    unique[sha]=metadata
                row.update(unique[sha])
            except (ValueError,OSError,UnicodeError,struct.error) as error:
                row.update(status='NOT_DECODED',error=str(error))
            counts[row['status']]+=1
            dest.write(json.dumps(row,allow_nan=False)+'\n')
    summary=dict(files=sum(counts.values()),statuses=dict(counts),unique_decoded_hashes=len(unique),
                 unique_section_totals=dict(totals),unique_warnings=dict(warnings),
                 all_asset_semantics_decoded=False,collision_geometry_verified=False,
                 parser_provenance='FauFau 1.5.4 BMesh32 layout; bounded reader and exact client byte evidence',
                 parser_source_sha256=hashlib.sha256(provenance.read_bytes()).hexdigest())
    (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
    return summary


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run');parser.add_argument('output');args=parser.parse_args()
    print(json.dumps(build(args.run,args.output),indent=2))

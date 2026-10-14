import importlib.util
import math
import struct
import unittest


def array(fmt, rows):
    return struct.pack('<i', len(rows)) + b''.join(struct.pack('<'+fmt, *row) for row in rows)


def sample(lod=0, trailer=b'', rig=False):
    header = struct.pack('<5sHB6fBB', b'bMesh', 32, 0, 0,0,0,1,1,0,0,1)
    prefix = header + array('3f', [(0,0,0),(1,0,0),(0,1,0)]) + struct.pack('<i', lod)
    if lod:
        return prefix + b'UNKNOWN LOD'
    prefix += array('4B', [(127,127,255,0)]*3)
    prefix += array('2f', [(0,0),(1,0),(0,1),(1,1)]) + array('2f', [])
    prefix += array('4B', [(255,127,127,255)]*4) + array('I', [])
    prefix += array('I', [(0,),(1,),(2,),(0,)]) + array('3I', [(3,1,2)])
    matrix = [1.0 if x%5==0 else 0.0 for x in range(16)]
    name = b'root\0' + bytes(59)
    prefix += array('64si32f4B', [(name,-1,*matrix,*matrix,1,0,0,0)] if rig else [])
    prefix += array('2I', [(0,1)] if rig else [])
    prefix += array('2B', [(255,0)] if rig else [])
    prefix += array('64si80f', [(name,0,*matrix*5)] if rig else [])
    prefix += struct.pack('<i', 4) + b'ref\0' + struct.pack('<QB',123,0)
    prefix += array('Hee', []) + array('HeHeHe', [])
    material = b'00012345\0'
    prefix += struct.pack('<iI', 1,len(material)) + material + struct.pack('<4I',0,1,0,3)
    return prefix + trailer


class MeshLayoutTests(unittest.TestCase):
    def decoder(self):
        spec = importlib.util.find_spec('Tools.client_knowledge.mesh_layout')
        self.assertIsNotNone(spec, 'Missing bounded model layout recovery')
        from Tools.client_knowledge.mesh_layout import decode
        return decode

    def test_faces_are_mapped_through_face_index_instead_of_vertex_array(self):
        metadata, content = self.decoder()(sample())
        self.assertEqual(content['faces'], [[3,1,2]])
        self.assertEqual(content['triangles_position_indices'], [[0,1,2]])
        self.assertTrue(metadata['topology_index_ranges_valid'])
        self.assertFalse(metadata['collision_geometry_verified'])
        self.assertFalse(metadata['all_asset_semantics_decoded'])
        self.assertEqual(metadata['remaining_bytes'], 0)

    def test_skeleton_weights_hardpoints_and_materials_are_preserved(self):
        metadata, content = self.decoder()(sample(rig=True))
        self.assertEqual(content['bones'][0]['name'], 'root')
        self.assertEqual(content['bones'][0]['parent'], -1)
        self.assertEqual(content['bone_weights'], [[255,0]])
        self.assertEqual(content['hardpoints'][0]['name'], 'root')
        self.assertEqual(content['materials'][0]['name'], '00012345')
        self.assertEqual(metadata['remaining_bytes'], 0)

    def test_nonzero_vertex_lod_preserves_opaque_tail_without_guessing_stride(self):
        data = sample(lod=2)
        metadata, content = self.decoder()(data)
        self.assertEqual(metadata['status'], 'MESH_VERTEX_LOD_LAYOUT_UNKNOWN')
        self.assertEqual(data[metadata['decoded_bytes']:], b'UNKNOWN LOD')
        self.assertNotIn('faces', content)

    def test_truncated_and_unbounded_arrays_are_rejected(self):
        decode = self.decoder()
        with self.assertRaises(ValueError):
            decode(sample()[:-1])
        bad = bytearray(sample())
        struct.pack_into('<i', bad, 34, 2147483647)
        with self.assertRaises(ValueError):
            decode(bad)

    def test_trailing_bytes_and_invalid_index_semantics_are_explicit(self):
        metadata, content = self.decoder()(sample(trailer=b'OPAQUE'))
        self.assertEqual(metadata['remaining_bytes'], 6)
        self.assertFalse(metadata['layout_consumed_entire_file'])
        bad = bytearray(sample())
        face_offset = 38+36+4+(4+12)+(4+32)+4+(4+16)+4+(4+16)+4
        struct.pack_into('<I', bad, face_offset, 999)
        metadata, content = self.decoder()(bad)
        self.assertFalse(metadata['topology_index_ranges_valid'])
        self.assertEqual(content['faces'][0][0], 999)
        self.assertNotIn('triangles_position_indices', content)

    def test_nonfinite_geometry_is_rejected(self):
        bad = bytearray(sample())
        struct.pack_into('<f', bad, 38, math.nan)
        with self.assertRaises(ValueError):
            self.decoder()(bad)

    def test_nonfinite_uvs_keep_original_nan_bits_without_claiming_corrupt_geometry(self):
        bad=bytearray(sample())
        bad[98:102]=bytes.fromhex('0100807f')
        metadata,content=self.decoder()(bad)
        self.assertEqual(content['texture_uvs'][0][0],None)
        self.assertEqual(metadata['nonfinite_attribute_values'],1)
        raw=content['nonfinite_attribute_sections'][0]
        self.assertEqual(raw['file_offset'],98)
        self.assertTrue(raw['raw_hex'].startswith('0100807f'))
        self.assertTrue(metadata['topology_index_ranges_valid'])
        self.assertFalse(metadata['all_asset_semantics_decoded'])


if __name__=='__main__':
    unittest.main()

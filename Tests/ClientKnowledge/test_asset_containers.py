import struct
import unittest
import zlib

from Tools.client_knowledge.asset_containers import worldmap, zone, mesh_vertices


class AssetContainerTests(unittest.TestCase):
    def world(self, payload=b'exact recovered bytes'):
        compressed = zlib.compress(payload)
        header = bytearray(77)
        header[:4] = b'GTNO'
        struct.pack_into('<III', header, 4, 2, 0, 45)
        struct.pack_into('<II', header, 69, len(payload), len(compressed))
        return bytes(header) + compressed

    def test_worldmap_decompression_keeps_exact_bytes_and_rejects_bad_checksums(self):
        metadata, recovered = worldmap(self.world())
        self.assertEqual(recovered, b'exact recovered bytes')
        self.assertFalse(metadata['payload_semantics_decoded'])
        bad = bytearray(self.world())
        bad[-1] ^= 1
        with self.assertRaises(ValueError):
            worldmap(bytes(bad))

    def test_worldmap_rejects_truncation_inconsistent_lengths_and_output_bombs(self):
        with self.assertRaises(ValueError):
            worldmap(self.world()[:-1])
        bad = bytearray(self.world())
        struct.pack_into('<I', bad, 69, 100)
        with self.assertRaises(ValueError):
            worldmap(bytes(bad))
        with self.assertRaises(ValueError):
            worldmap(self.world(b'x'*1000), max_output=100)

    def test_zone_exposes_header_without_claiming_the_rest_of_the_file(self):
        data = struct.pack('<4sIqI', b'ZONE', 8, 1234, 5) + b'Test\0OPAQUE'
        metadata = zone(data)
        self.assertEqual(metadata['name'], 'Test')
        self.assertEqual(metadata['remaining_bytes'], 6)
        self.assertFalse(metadata['fully_decoded'])
        with self.assertRaises(ValueError):
            zone(data[:23])

    def test_mesh_vertices_keep_coordinates_without_certifying_collision_geometry(self):
        data = struct.pack('<5sHB6fBBi', b'bMesh', 32, 0, -1,-1,0,1,1,2,0,1,1)
        data += struct.pack('<3f', 0.25,-0.5,2) + b'OPAQUE'
        metadata, vertices = mesh_vertices(data)
        self.assertEqual(vertices, [[0.25,-0.5,2.0]])
        self.assertEqual(metadata['remaining_bytes'], 6)
        self.assertFalse(metadata['collision_geometry_verified'])
        with self.assertRaises(ValueError):
            mesh_vertices(data[:40])
        bad = bytearray(data)
        struct.pack_into('<H', bad, 5, 33)
        with self.assertRaises(ValueError):
            mesh_vertices(bytes(bad))


if __name__ == '__main__':
    unittest.main()

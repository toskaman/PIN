import importlib.util
import struct
import unittest


MARKER = struct.pack('<Q',0x12ed5a12ed5b12ed)


def node(identifier,body):
    return MARKER+struct.pack('<II',identifier,len(body))+body


def zone(body):
    return struct.pack('<4sIqI',b'ZONE',8,123,5)+b'Test\0'+node(0x30000,body)


class OpaqueAssetTests(unittest.TestCase):
    def module(self):
        spec=importlib.util.find_spec('Tools.client_knowledge.opaque_asset_index')
        self.assertIsNotNone(spec,'Missing opaque asset evidence index')
        from Tools.client_knowledge import opaque_asset_index
        return opaque_asset_index

    def test_strings_keep_exact_offsets_encoding_and_binary_context(self):
        data=b'\x00MissionTest\x00'+b'ActionMove'.decode().encode('utf-16le')+b'\0\0'
        records=self.module().strings(data)
        self.assertIn(dict(offset=1,encoding='ASCII',text='MissionTest',byte_length=11),records)
        # The preceding ASCII t+NUL is also a valid UTF16LE pair: retain the exact
        # candidate instead of inventing a boundary at the intended string name.
        self.assertIn(dict(offset=11,encoding='UTF16LE_ASCII',text='tActionMove',byte_length=22),records)
        self.assertNotIn('semantics',records[0])

    def test_zone_candidates_have_bounded_parent_intervals_and_explicit_opaque_gaps(self):
        data=zone(b'PREFIX'+node(0x100,b'OPAQUE')+node(0x200,b'NEXT')+b'END')
        report=self.module().zone_nodes(data)
        self.assertEqual(len(report['nodes']),3)
        self.assertEqual(report['nodes'][1]['parent_candidate'],0)
        self.assertEqual(report['nodes'][1]['payload_bytes'],6)
        self.assertEqual(report['nodes'][0]['unclassified_ranges'][0]['length'],6)
        self.assertFalse(report['payload_semantics_decoded'])
        self.assertEqual(report['candidate_interval_conflicts'],0)

    def test_truncated_root_and_unsupported_version_are_rejected(self):
        module=self.module()
        with self.assertRaises(ValueError):module.zone_nodes(zone(b'a')[:-1])
        bad=bytearray(zone(b'a'));struct.pack_into('<I',bad,4,9)
        with self.assertRaises(ValueError):module.zone_nodes(bad)

    def test_marker_with_out_of_bounds_length_is_recorded_as_rejected_candidate(self):
        data=zone(MARKER+struct.pack('<II',0x123,0xffffffff)+b'TAIL')
        report=self.module().zone_nodes(data)
        self.assertEqual(len(report['nodes']),1)
        self.assertEqual(len(report['rejected_candidates']),1)
        self.assertEqual(report['nodes'][0]['unclassified_ranges'][0]['length'],20)


if __name__=='__main__':unittest.main()

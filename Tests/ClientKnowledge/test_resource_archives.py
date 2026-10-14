import hashlib
import struct
import unittest
import zlib


MARKER = struct.pack('<Q', 0x12ed5a12ed5b12ed)


def node(identifier, payload):
    return MARKER + struct.pack('<II', identifier, len(payload)) + payload


def aface(payload):
    return b'AFACE' + struct.pack('<II', 100, len(payload)) + zlib.compress(payload)


def lpf(entries):
    return b'LPSF' + bytes.fromhex('c211aac25f72d388') + struct.pack('<I', len(entries)) + b''.join(
        struct.pack('<II', identifier, len(payload)) for identifier, payload in entries
    ) + b''.join(payload for _, payload in entries)


def datapack(entries):
    offset = 9 + 6 * (len(entries) + 1)
    directory = []
    for identifier, payload in entries:
        directory.append(struct.pack('<HI', identifier, offset))
        offset += len(payload)
    return struct.pack('<IIB', 4, len(entries), 0) + b''.join(directory) + struct.pack('<HI', 0, offset) + b''.join(
        payload for _, payload in entries)


class ResourceArchiveTests(unittest.TestCase):
    def module(self):
        from Tools.client_knowledge import resource_archives
        return resource_archives

    def test_datapack_preserves_zero_id_empty_entries_offsets_and_hashes(self):
        data = datapack([(0, b'index'), (5, b''), (19, b'script')])
        report = self.module().datapack_v4(data)
        self.assertEqual(report['entries'][0]['resource_id'], 0)
        self.assertEqual(report['entries'][0]['offset'], 33)
        self.assertEqual(report['entries'][1]['size'], 0)
        self.assertEqual(report['entries'][2]['sha256'], hashlib.sha256(b'script').hexdigest())
        self.assertEqual(report['consumed_bytes'], len(data))

    def test_datapack_rejects_truncation_unsorted_offsets_duplicates_and_trailing_bytes(self):
        module = self.module()
        original = datapack([(0, b'index'), (1, b'data')])
        cases = [original[:12], original + b'x']
        bad = bytearray(original); struct.pack_into('<I', bad, 17, 1); cases.append(bad)
        bad = bytearray(original); struct.pack_into('<H', bad, 15, 0); cases.append(bad)
        bad = bytearray(original); bad[8] = 9; cases.append(bad)
        for data in cases:
            with self.subTest(data=bytes(data[:22])):
                with self.assertRaises(ValueError): module.datapack_v4(data)

    def test_inspector_names_preserve_unicode_alignment_and_exact_resource_ids(self):
        name = 'Images/é.png'; encoded = name.encode('utf-16le')
        body = struct.pack('<III', 7, 1, 1) + struct.pack('<I', len(encoded) // 2) + encoded
        body += b'\0' * ((-len(body) - 4) % 4) + struct.pack('<II', 3, 5)
        data = struct.pack('<I', len(body)) + body
        self.assertEqual(self.module().inspector_names(data, {5})['names'], [{'name': name, 'resource_id': 5}])
        with self.assertRaises(ValueError): self.module().inspector_names(data, {4})
        with self.assertRaises(ValueError): self.module().inspector_names(data + b'x', {5})

    def test_lpf_empty_and_contiguous_directory(self):
        module = self.module()
        self.assertEqual(module.lpf_directory(lpf([]))['entries'], [])
        data = lpf([(17, b'abc'), (99, b'xyz')])
        report = module.lpf_directory(data)
        self.assertEqual([e['offset'] for e in report['entries']], [32, 35])
        self.assertEqual([e['dialog_identifier'] for e in report['entries']], [17, 99])
        self.assertEqual(report['consumed_bytes'], len(data))

    def test_lpf_rejects_invalid_magic_truncated_table_wrong_lengths_and_duplicate_ids(self):
        module = self.module()
        data = lpf([(17, b'abc')])
        for bad in (b'XXXX' + data[4:], data[:20], data[:-1], data + b'x', lpf([(17, b'a'), (17, b'b')])):
            with self.assertRaises(ValueError): module.lpf_directory(bad)

    def test_aface_bounded_decompression_rejects_truncation_tail_and_wrong_declared_size(self):
        module = self.module(); data = aface(node(0x10000, struct.pack('<IIII', 0, 0, 30, 0xfffffffe)))
        decoded, report = module.decode_aface(data)
        self.assertEqual(report['version'], 100)
        self.assertEqual(len(decoded), report['decoded_bytes'])
        self.assertEqual(report['layers'][0]['track_count'], 0)
        for bad in (data[:-1], data + b'x', data[:9] + struct.pack('<I', 1) + data[13:]):
            with self.assertRaises(ValueError): module.decode_aface(bad)
        with self.assertRaises(ValueError): module.decode_aface(data, max_decoded_bytes=2)

    def test_aface_tracks_and_event_bytes_keep_uncertain_meanings_explicit(self):
        tracks = struct.pack('<IIII', 1, 122, 30, 0xfffffffe) + struct.pack('<IfI', 1, .5, 4)
        events = struct.pack('<I', 1) + struct.pack('<III', 10, 20, 6) + b'Motion'
        decoded, report = self.module().decode_aface(aface(node(0x10000, tracks) + node(0x20000, events)))
        self.assertEqual(report['layers'][0]['tracks'][0]['keys'][0]['value_float'], .5)
        self.assertEqual(report['layers'][0]['tracks'][0]['keys'][0]['word_1_uint32'], 4)
        self.assertEqual(report['layers'][1]['events'][0]['text_utf8'], 'Motion')
        self.assertFalse(report['semantic_relationships_verified'])
        self.assertEqual(report['consumed_decoded_bytes'], len(decoded))

    def test_aface_rejects_malicious_counts_and_out_of_bounds_layers(self):
        module = self.module()
        for payload in (node(0x10000, struct.pack('<IIII', 0xffffffff, 0, 30, 0)),
                        MARKER + struct.pack('<II', 0x10000, 100) + b'x',
                        node(0x20000, struct.pack('<IIII', 1, 0, 0, 100) + b'x')):
            with self.assertRaises(ValueError): module.decode_aface(aface(payload))

    def test_node_forest_supports_siblings_and_preserves_non_node_ranges(self):
        data = b'SCZN' + struct.pack('<I', 1) + node(0x100, b'PREFIX' + node(0x200, b'x')) + node(0x101, b'next')
        report = self.module().node_forest(data, 8)
        self.assertEqual(report['root_candidates'], [0, 2])
        self.assertEqual(report['nodes'][1]['parent_candidate'], 0)
        self.assertEqual(report['nodes'][0]['unclassified_ranges'][0]['length'], 6)
        self.assertEqual(report['unclassified_file_ranges'], [])
        self.assertFalse(report['payload_semantics_decoded'])


if __name__ == '__main__':
    unittest.main()

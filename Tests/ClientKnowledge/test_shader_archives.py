import struct
import unittest


def entry(key, tokens, dependencies=(11,)):
    payload=bytes([len(dependencies)])+b''.join(struct.pack('<Q', d) for d in dependencies)+struct.pack('<I', len(tokens))+tokens
    return struct.pack('<QI', key, len(payload))+payload


def archive():
    vertex=struct.pack('<II', 0xfffe0300, 0xffff)
    pixel=struct.pack('<II', 0xffff0300, 0xffff)
    meta=b'shaders/test.shd\0'+struct.pack('<QI', 123, 1)+struct.pack('<IQQ', 7, 11, 22)
    return struct.pack('<II', 22, 1)+entry(11, vertex)+struct.pack('<I', 1)+entry(22, pixel, (31, 32))+struct.pack('<I', 1)+meta


class ShaderArchiveTests(unittest.TestCase):
    def module(self):
        from Tools.client_knowledge import shader_archives
        return shader_archives

    def test_bytecode_and_named_variants_are_linked_by_exact_group_hashes(self):
        data=archive(); report=self.module().parse(data)
        self.assertEqual(len(report['shaders']), 2)
        self.assertEqual(report['shaders'][0]['stage'], 'vertex')
        self.assertEqual(report['shaders'][1]['dependencies_hex'], ['000000000000001f', '0000000000000020'])
        self.assertEqual(report['named_sets'][0]['variants'][0]['vertex_key_hex'], '000000000000000b')
        self.assertEqual(report['unresolved_variant_references'], [])
        self.assertEqual(report['consumed_bytes'], len(data))
        self.assertFalse(report['original_hlsl_recovered'])

    def test_bounded_sections_reject_bad_versions_lengths_and_unterminated_names(self):
        module=self.module(); data=archive()
        bad=bytearray(data); struct.pack_into('<I', bad, 16, 0xffffffff)
        for value in (b'\0'*4+data[4:], data[:17], data[:-1], bad, data+b'x'):
            with self.assertRaises(ValueError): module.parse(value)

    def test_unresolved_variant_references_remain_visible(self):
        data=bytearray(archive()); struct.pack_into('<Q', data, len(data)-8, 99)
        report=self.module().parse(data)
        self.assertEqual(report['unresolved_variant_references'][0]['key_hex'], '0000000000000063')


if __name__=='__main__': unittest.main()

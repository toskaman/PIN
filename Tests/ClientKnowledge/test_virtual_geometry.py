import lzma
import struct
import unittest
import zlib


class VirtualGeometryTests(unittest.TestCase):
    def module(self):
        from Tools.client_knowledge import virtual_geometry
        return virtual_geometry

    def index(self, size=20):
        return struct.pack('<IBI',3,1,2)+struct.pack('<QIHH',0,123,1,size)+b'\x01'+b'\0'*255+struct.pack('<QIH',size,0xffffffff,0)+struct.pack('<I3I',1,7,8,9)

    def test_index_parses_unaligned_fields_usage_bits_empty_pages_and_reference_words(self):
        report=self.module().parse_index(self.index(),20)
        self.assertEqual(report['pages'][0]['packed_bytes'],20)
        self.assertEqual(report['pages'][0]['usage_population'],1)
        self.assertEqual(report['pages'][1]['record_count'],0)
        self.assertEqual(report['references'][0]['raw_words'],[7,8,9])
        self.assertEqual(report['consumed_index_bytes'],len(self.index()))

    def test_index_rejects_overruns_trailing_bytes_and_count_above_native_limit(self):
        module=self.module(); original=self.index(); bad=bytearray(original); struct.pack_into('<H',bad,21,2049)
        for value in (original[:-1],original+b'x',bad):
            with self.assertRaises(ValueError): module.parse_index(value,20)
        with self.assertRaises(ValueError): module.parse_index(original,19)

    def test_page_decoding_checks_flag_stride_and_exact_crc_before_acceptance(self):
        raw=struct.pack('<3f',1,2,3)+b'\0'*11
        packed=b'\0\x5d\x00\x00\x01\x00'+lzma.compress(raw,format=lzma.FORMAT_RAW,
            filters=[dict(id=lzma.FILTER_LZMA1,dict_size=65536,lc=3,lp=0,pb=2)])
        full,report=self.module().decode_page(packed,1,zlib.crc32(raw))
        self.assertEqual(full,raw);self.assertEqual(report['record_stride'],23)
        with self.assertRaises(ValueError): self.module().decode_page(packed,1,0)
        with self.assertRaises(ValueError): self.module().decode_page(b'\x02'+packed[1:],1,zlib.crc32(raw))


if __name__=='__main__':unittest.main()

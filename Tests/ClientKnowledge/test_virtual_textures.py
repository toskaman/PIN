import struct
import unittest
from Tools.client_knowledge.virtual_textures import fastlz2, index_blocks


class VirtualTextureTests(unittest.TestCase):
    def test_literals_overlap_and_extended_match(self):
        self.assertEqual(fastlz2(b'\x22abc\x20\x02', 6), b'abcabc')
        self.assertEqual(fastlz2(b'\x20a\xe0\x01\x00', 11), b'a'*11)

    def test_far_reference(self):
        literals = b'\x3f' + bytes(range(32))
        literals += (b'\x1f' + bytes(range(32)))*255
        self.assertEqual(fastlz2(literals+b'\x3f\xff\x00\x00', 8195), bytes(range(32))*256+b'\x00\x01\x02')

    def test_corruption_and_output_limit(self):
        for raw,limit in ((b'',10),(b'\x60a',10),(b'\x21a',10),(b'\x20a\x3f\xff',20),(b'\x20a\x20\x01',20),(b'\x20a\xe0\xff',20),(b'\x22abc',2)):
            with self.subTest(raw=raw), self.assertRaises(ValueError): fastlz2(raw,limit)

    def test_index_exact_boundaries(self):
        raw=struct.pack('<II',1,0)+7*(struct.pack('<I',2)+b'\x20a')
        header,blocks=index_blocks(raw)
        self.assertEqual(header,[])
        self.assertEqual(len(blocks),7)
        for broken in (raw[:-1],raw+b'x',struct.pack('<II',2,0)+raw[8:],struct.pack('<II',1,999999)+raw[8:]):
            with self.assertRaises(ValueError):index_blocks(broken)


if __name__=='__main__':unittest.main()

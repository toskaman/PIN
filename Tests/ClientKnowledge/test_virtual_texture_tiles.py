import lzma
import struct
import unittest
import zlib
from Tools.client_knowledge.virtual_texture_tiles import decode_tile,sized_segment


class TileTests(unittest.TestCase):
    def setUp(self):
        self.planes=b'a'*0x4000+b'b'*0x4000+b'c'*0x4000
        self.crc=zlib.crc32(self.planes[:0x4000])^zlib.crc32(self.planes[0x4000:0x8000])^zlib.crc32(self.planes[0x8000:])
        self.props=b'\x5d'+struct.pack('<I',65536)

    def test_raw_tile_crc_and_tail(self):
        packed=self.props+struct.pack('<I',0x0d00c000)+self.planes+b'tail'
        decoded,intermediate,details=decode_tile(packed,self.crc)
        self.assertEqual(decoded,self.planes);self.assertEqual(details['trailing_bytes_hex'],b'tail'.hex())
        with self.assertRaises(ValueError):decode_tile(packed,self.crc^1)

    def test_sized_lzma_boundary(self):
        filters=[dict(id=lzma.FILTER_LZMA1,dict_size=65536,lc=3,lp=0,pb=2)]
        packed=lzma.compress(self.planes,format=lzma.FORMAT_RAW,filters=filters)
        raw,n=sized_segment(packed+b'next',93,65536,len(self.planes))
        self.assertEqual(raw,self.planes);self.assertLess(n,len(packed))
        tile=self.props+struct.pack('<I',0x0100c000)+packed
        self.assertEqual(decode_tile(tile,self.crc)[0],self.planes)

    def test_planar_repacking(self):
        original=bytes(i%251 for i in range(0xc000));parts=[]
        filters=[dict(id=lzma.FILTER_LZMA1,dict_size=65536,lc=3,lp=0,pb=2)]
        for start,stop in ((0,0x3000),(0x3000,0x7800),(0x7800,0xc000)):
            packed=lzma.compress(original[start:stop],format=lzma.FORMAT_RAW,filters=filters)
            _,n=sized_segment(packed,93,65536,stop-start);parts.append(packed[:n])
        packed=self.props+struct.pack('<I',0x1000c000)+b'\x5d'*3+b''.join(parts)
        expected=[]
        for layer in range(3):
            out=bytearray()
            for i in range(1024):
                out.extend(original[0xa800+layer*0x800+2*i:0xa800+layer*0x800+2*i+2])
                out.extend(original[0x3000+layer*0x1800+6*i:0x3000+layer*0x1800+6*i+6])
                out.extend(original[0x7800+layer*0x1000+4*i:0x7800+layer*0x1000+4*i+4])
                out.extend(original[layer*0x1000+4*i:layer*0x1000+4*i+4])
            expected.append(out)
        crc=zlib.crc32(expected[0])^zlib.crc32(expected[1])^zlib.crc32(expected[2])
        decoded,intermediate,_=decode_tile(packed,crc)
        self.assertEqual(decoded,b''.join(expected));self.assertEqual(intermediate,original)

    def test_corruption_and_properties(self):
        for raw in (b'',self.props+struct.pack('<I',0x0200c000),self.props+struct.pack('<I',0x0d00c001),self.props+struct.pack('<I',0x0d00c000)+b'x'):
            with self.assertRaises(ValueError):decode_tile(raw,0)
        for prop,dictionary in ((255,65536),(93,1),(93,2**30)):
            with self.assertRaises(ValueError):sized_segment(b'x',prop,dictionary,10)


if __name__=='__main__':unittest.main()

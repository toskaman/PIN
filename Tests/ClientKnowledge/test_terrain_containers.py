import lzma
import struct
import unittest
import zlib

from Tools.client_knowledge.terrain_containers import gtchunk


class TerrainContainerTests(unittest.TestCase):
    def sample(self):
        marker=0x12ed5a12ed5b12ed
        compressed=lzma.compress(b'original terrain bytes',format=lzma.FORMAT_RAW,
            filters=[dict(id=lzma.FILTER_LZMA1,dict_size=1<<20,lc=3,lp=0,pb=2)])
        dat=b'DAT2'+bytes([93])+struct.pack('<I',1<<20)+compressed
        data=b'DATA'+zlib.compress(b'original LOD bytes')
        node=struct.pack('<QIiIII6f',marker,3,36,0,len(dat),22,0,0,0,0,0,0)
        lod=struct.pack('<QIiIIIII',marker,2,20+len(node),0,0,0,len(data),18)+node
        header=struct.pack('<QIiIQI',marker,1,16+len(lod),8,1234,1)+lod
        return header+data+dat

    def test_terrain_payloads_and_offsets_are_preserved_with_explicit_unknown_semantics(self):
        metadata,payloads=gtchunk(self.sample())
        self.assertEqual([row[1] for row in payloads],[b'original LOD bytes',b'original terrain bytes'])
        self.assertEqual(metadata['lods'],1)
        self.assertFalse(metadata['payload_semantics_decoded'])

    def test_invalid_marker_truncation_and_impossible_sizes_are_rejected(self):
        bad=bytearray(self.sample());bad[0]=0
        with self.assertRaises(ValueError):gtchunk(bytes(bad))
        with self.assertRaises(ValueError):gtchunk(self.sample()[:-4])
        bad=bytearray(self.sample());struct.pack_into('<I',bad,28,1000)
        with self.assertRaises(ValueError):gtchunk(bytes(bad))
        with self.assertRaises(ValueError):gtchunk(self.sample(),max_output=5)

    def test_encoded_bytes_beyond_declared_size_are_preserved_and_flagged(self):
        bad=bytearray(self.sample())
        struct.pack_into('<I',bad,92,21)
        metadata,payloads=gtchunk(bytes(bad))
        self.assertEqual(payloads[-1][1],b'original terrain bytes')
        sub=metadata['records'][0]['subchunks'][0]
        self.assertFalse(sub['decoded_size_matches_header'])
        self.assertEqual(sub['decoded_actual_bytes'],22)


if __name__=='__main__':unittest.main()

import lzma
import struct
import unittest


def compressed(data):
    return b'\x5d\x00\x00\x01\x00' + lzma.compress(data, format=lzma.FORMAT_RAW,
        filters=[dict(id=lzma.FILTER_LZMA1, dict_size=65536, lc=3, lp=0, pb=2)])


def record(name, body, offset=0):
    packed = compressed(body)
    fields = struct.pack('<6I', 0xa1007, 4, 4, 0, 16, 1)
    pixel = struct.pack('<II4s5I', 32, 4, b'DXT5', 0, 0, 0, 0, 0)
    caps = struct.pack('<4I', 0x1000, 0, 0, 0)
    return name.encode()+b'\0'+fields+pixel+caps+struct.pack('<4I', 0, len(body), offset, len(packed)), packed


class TextureArchiveTests(unittest.TestCase):
    def module(self):
        from Tools.client_knowledge import texture_archives
        return texture_archives

    def test_raw_lzma_is_bounded_and_retains_eof_information(self):
        data = b'payload' * 30
        decoded, report = self.module().raw_lzma(compressed(data), len(data))
        self.assertEqual(decoded, data)
        self.assertTrue(report['end_marker_seen'])
        for blob, size in ((compressed(data), 2), (compressed(data)[:-12], len(data)),
                           (compressed(data)+b'x', len(data)), (b'\xff'+compressed(data)[1:], len(data))):
            with self.assertRaises(ValueError): self.module().raw_lzma(blob, size)

    def test_lowmip_directory_reconstructs_all_fields_and_exact_payload_boundaries(self):
        metadata, blob = record('00000000\\00000001.dds', b'x'*16)
        directory = struct.pack('<I', 1)+metadata; packed = compressed(directory)
        data = b'LMTD'+struct.pack('<II', len(directory), len(packed))+packed+blob
        decoded, report = self.module().lowmip_directory(data)
        self.assertEqual(decoded, directory)
        self.assertEqual(report['entries'][0]['source_name'], '00000000\\00000001.dds')
        self.assertEqual(report['entries'][0]['pixel_fourcc'], 'DXT5')
        self.assertEqual(report['entries'][0]['payload_offset']+len(blob), len(data))
        for bad in (data[:-1], data+b'x'):
            with self.assertRaises(ValueError): self.module().lowmip_directory(bad)

    def test_declared_size_surplus_is_only_accepted_explicitly_and_preserved_exactly(self):
        blob=compressed(b'body\x00\x01')
        with self.assertRaises(ValueError): self.module().raw_lzma(blob, 4)
        full, report=self.module().raw_lzma(blob, 4, max_preserved_surplus=2)
        self.assertEqual(full, b'body\x00\x01')
        self.assertEqual(report['surplus_bytes_hex'], '0001')
        self.assertFalse(report['surplus_meaning_verified'])
        with self.assertRaises(ValueError): self.module().raw_lzma(blob, 4, max_preserved_surplus=1)

    def test_lowmip_rejects_missing_name_terminators_duplicate_names_and_noncontiguous_data(self):
        module = self.module()
        metadata, blob = record('one.dds', b'x'*16, offset=1)
        for directory in (struct.pack('<I', 1)+b'nonterminated', struct.pack('<I', 1)+metadata,
                          struct.pack('<I', 2)+metadata+metadata):
            packed=compressed(directory)
            with self.assertRaises(ValueError):
                module.lowmip_directory(b'LMTD'+struct.pack('<II', len(directory), len(packed))+packed+blob)

    def test_single_surface_preserves_unused_zero_mip_count_without_rejecting_valid_dds(self):
        metadata, blob = record('one.dds', b'x'*16)
        metadata = bytearray(metadata); start = metadata.index(0)+1
        struct.pack_into('<I', metadata, start, 0x81007)
        struct.pack_into('<I', metadata, start+20, 0)
        directory = struct.pack('<I', 1)+metadata; packed=compressed(directory)
        _, report=self.module().lowmip_directory(b'LMTD'+struct.pack('<II', len(directory), len(packed))+packed+blob)
        self.assertEqual(report['entries'][0]['original_dds_words'][5], 0)
        self.assertEqual(report['entries'][0]['low_mip_count'], 1)

    def test_derived_dds_header_has_standard_length_dimensions_and_exact_body(self):
        metadata, blob = record('one.dds', b'x'*16)
        directory=struct.pack('<I', 1)+metadata; packed=compressed(directory)
        _, report = self.module().lowmip_directory(b'LMTD'+struct.pack('<II', len(directory), len(packed))+packed+blob)
        dds = self.module().derived_dds(report['entries'][0], b'x'*16)
        self.assertEqual(len(dds), 144)
        self.assertEqual(dds[:4], b'DDS ')
        self.assertEqual(struct.unpack_from('<III', dds, 12), (4, 4, 16))
        self.assertEqual(dds[128:], b'x'*16)
        with self.assertRaises(ValueError): self.module().derived_dds(report['entries'][0], b'x')

    def test_overlay_mips_have_exact_lengths_raw_subregions_and_explicit_unknown_meaning(self):
        # One primary byte, one secondary record: tag2, uint32 length2, opaque bytes.
        layer = struct.pack('<I', 1)+b'\x01'+b'\x01\x02'+struct.pack('<I', 2)+b'ab'
        data = b'OVLM'+struct.pack('<4I', 1, 1, 1, 1)+struct.pack('<I', len(layer))+layer
        report = self.module().overlay_mask(data)
        self.assertEqual(report['levels'][0]['primary_bytes_hex'], '01')
        self.assertEqual(report['levels'][0]['secondary_records'][0]['data_bytes_hex'], '6162')
        self.assertFalse(report['mask_pixels_decoded'])
        for bad in (data[:-1], data+b'x', b'OVLM'+struct.pack('<4I', 1, 1, 1, 100)):
            with self.assertRaises(ValueError): self.module().overlay_mask(bad)

    def test_derived_volume_header_reduces_depth_as_well_as_width_and_height(self):
        metadata, blob=record('volume.dds', b'x'*16)
        metadata=bytearray(metadata); start=metadata.index(0)+1
        struct.pack_into('<6I', metadata, start, 0x8a1007, 4, 4, 8, 16, 3)
        struct.pack_into('<I', metadata, start+72, 1)
        directory=struct.pack('<I', 1)+metadata; packed=compressed(directory)
        _, report=self.module().lowmip_directory(b'LMTD'+struct.pack('<II', len(directory), len(packed))+packed+blob)
        entry=report['entries'][0]; self.assertEqual(entry['low_depth'], 4)
        dds=self.module().derived_dds(entry, b'x'*16)
        self.assertEqual(struct.unpack_from('<I', dds, 24)[0], 4)


if __name__ == '__main__':
    unittest.main()

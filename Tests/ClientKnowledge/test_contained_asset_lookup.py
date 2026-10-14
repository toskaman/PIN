import json
from pathlib import Path
import sqlite3
import tempfile
import unittest


class ContainedLookupTests(unittest.TestCase):
    def test_contained_queries_keep_container_identity_and_ambiguous_matches(self):
        from Tools.client_knowledge import asset_lookup
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'assets.sqlite'; c=sqlite3.connect(path)
            c.execute('CREATE TABLE contained(container_source TEXT,kind TEXT,identifier TEXT,logical_name TEXT,filename TEXT,sha256 TEXT,payload_offset INTEGER,payload_bytes INTEGER,metadata_path TEXT,details TEXT)')
            for container in ('system/assetdb/0.lpf', 'system/assetdb/1.lpf'):
                c.execute('INSERT INTO contained VALUES(?,?,?,?,?,?,?,?,?,?)',
                          (container, 'LIPSYNC_DIALOG', '17', None, None, 'a'*64, 32, 99, '/evidence.json', json.dumps({'dialog_identifier':17})))
            c.execute('INSERT INTO contained VALUES(?,?,?,?,?,?,?,?,?,?)',
                      ('system/vt/lowmiptextures.pak', 'LOW_MIP_TEXTURE', '00000017.dds', '00000000/00000017.dds', '00000017.dds', 'b'*64, 16, 10, '/texture.json', '{}'))
            c.commit(); c.close()
            result=asset_lookup.contained(path, '17')
            self.assertEqual(len(result), 2)
            self.assertEqual(result[0]['payload_offset'], 32)
            self.assertEqual(result[0]['details']['dialog_identifier'], 17)
            self.assertEqual(asset_lookup.contained(path, '00000000\\00000017.dds')[0]['kind'], 'LOW_MIP_TEXTURE')
            self.assertEqual(len(asset_lookup.contained(path, 'A'*64)), 2)
            self.assertEqual(len(asset_lookup.contained(path, '00000017.dds')), 1)
            self.assertEqual(asset_lookup.contained(path, 'missing'), [])
            with self.assertRaises(ValueError): asset_lookup.contained(path, '', 0)


if __name__=='__main__': unittest.main()

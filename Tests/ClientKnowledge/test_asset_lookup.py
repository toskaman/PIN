import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


class AssetLookupTests(unittest.TestCase):
    def module(self):
        spec=importlib.util.find_spec('Tools.client_knowledge.asset_lookup')
        self.assertIsNotNone(spec,'Missing direct asset evidence lookup')
        from Tools.client_knowledge import asset_lookup
        return asset_lookup

    def fixture(self,path,mismatch=False):
        run=Path(path);(run/'corpus-expanded').mkdir();(run/'mesh-v2').mkdir()
        rows=[dict(source='system/assetdb/00001000/00001234.bMesh',sha256='a'*64,size=10,status='INVENTORIED_BINARY_NOT_DECODED'),
              dict(source='system/assetdb/00001000/00001234.mtl',sha256='b'*64,size=20,status='TEXT_EXTRACTED')]
        (run/'corpus-expanded/manifest.jsonl').write_text(''.join(json.dumps(r)+'\n' for r in rows))
        evidence=dict(source=rows[0]['source'],sha256='c'*64 if mismatch else 'a'*64,
                      status='MESH_LAYOUT_DECODED_SEMANTICS_PARTIAL',layout_file='a.mesh.json',collision_geometry_verified=False)
        (run/'mesh-v2/manifest.jsonl').write_text(json.dumps(evidence)+'\n')
        (run/'mesh-v2/summary.json').write_text('{}')
        return run

    def test_numeric_filename_queries_preserve_ambiguous_extensions_and_evidence(self):
        module=self.module()
        with tempfile.TemporaryDirectory() as temporary:
            run=self.fixture(temporary);database=run/'assets.sqlite'
            module.build(run,database)
            rows=module.lookup(database,'1234')
            self.assertEqual(len(rows),2)
            mesh=next(row for row in rows if row['suffix']=='.bmesh')
            self.assertEqual(mesh['sha256'],'a'*64)
            self.assertFalse(mesh['evidence'][0]['metadata']['collision_geometry_verified'])
            self.assertEqual(len(module.lookup(database,'00001234.bMesh')),1)
            self.assertEqual(len(module.lookup(database,'a'*64)),1)

    def test_inconsistent_fingerprint_cannot_be_published(self):
        module=self.module()
        with tempfile.TemporaryDirectory() as temporary:
            run=self.fixture(temporary,mismatch=True)
            with self.assertRaises(ValueError):module.build(run,run/'assets.sqlite')

    def test_existing_database_and_invalid_limit_are_rejected(self):
        module=self.module()
        with tempfile.TemporaryDirectory() as temporary:
            run=self.fixture(temporary);database=run/'assets.sqlite'
            module.build(run,database)
            with self.assertRaises(FileExistsError):module.build(run,database)
            with self.assertRaises(ValueError):module.lookup(database,'1234',0)


if __name__=='__main__':unittest.main()

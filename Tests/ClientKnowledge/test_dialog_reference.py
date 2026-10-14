import json
from pathlib import Path
import sqlite3
import tempfile
import unittest
from Tools.client_knowledge import dialog_reference


class DialogReferenceTests(unittest.TestCase):
    def database(self, path):
        c=sqlite3.connect(path)
        c.executescript('''CREATE TABLE dialogs(id INTEGER,text_id INTEGER,row_ordinal INTEGER,values_json TEXT);
            CREATE TABLE localized(id INTEGER,row_ordinal INTEGER,values_json TEXT);
            CREATE TABLE lipsync(dialog_id INTEGER,container_source TEXT,packed_sha256 TEXT,metadata_path TEXT,details_json TEXT);
            CREATE TABLE provenance(key TEXT,value TEXT);''')
        c.execute('INSERT INTO dialogs VALUES(?,?,?,?)',(17,44,7,json.dumps({'id':17,'text_id':44,'next_id':9})))
        c.execute('INSERT INTO localized VALUES(?,?,?)',(44,2,json.dumps({'id':44,'english':'Message\0'})))
        c.execute('INSERT INTO lipsync VALUES(?,?,?,?,?)',(17,'system/assetdb/3.lpf','a'*64,'/container.json','{"offset":100}'))
        c.execute('INSERT INTO provenance VALUES(?,?)',('sources',json.dumps({'native_language_order':{'entries':[{'lpf_index':3,'code':'fr'}]}})))
        c.commit(); c.close()

    def test_id_join_preserves_ordinals_raw_terminators_and_native_language_mapping(self):
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'reference.sqlite'; self.database(path)
            result=dialog_reference.lookup(path,17)
            self.assertEqual(result['dialog_row_ordinal'],7)
            self.assertEqual(result['localized_text']['row_ordinal'],2)
            self.assertEqual(result['localized_text']['values']['english'],'Message\0')
            self.assertEqual(result['lipsync'][0]['native_language'],'fr')
            self.assertFalse(result['gameplay_semantics_validated'])
            self.assertIsNone(dialog_reference.lookup(path,7))

    def test_missing_text_and_lipsync_are_explicit(self):
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'reference.sqlite'; self.database(path)
            c=sqlite3.connect(path); c.execute('DELETE FROM localized'); c.execute('DELETE FROM lipsync'); c.commit(); c.close()
            result=dialog_reference.lookup(path,17)
            self.assertIsNone(result['localized_text']); self.assertEqual(result['lipsync'],[])

    def test_invalid_ids_are_rejected_before_any_database_open(self):
        for value in (-1,2**32,'17'):
            with self.assertRaises(ValueError): dialog_reference.lookup('missing.sqlite',value)


if __name__=='__main__': unittest.main()

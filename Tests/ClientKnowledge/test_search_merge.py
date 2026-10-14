import importlib.util
import json
from pathlib import Path
import sqlite3
import tempfile
import unittest

class SearchMergeTests(unittest.TestCase):
    def test_sdb_rows_keep_table_name_and_native_errors_remain_visible(self):
        module = Path(__file__).resolve().parents[2]/'Tools/client_knowledge/merge_search.py'
        spec = importlib.util.spec_from_file_location('merge_search', module)
        merger = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(merger)
        with tempfile.TemporaryDirectory() as tmp:
            run = Path(tmp)
            (run/'corpus-expanded').mkdir()
            source = sqlite3.connect(run/'corpus-expanded/knowledge.sqlite')
            source.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED,sha256 UNINDEXED,kind UNINDEXED,content)')
            source.commit(); source.close()
            (run/'corpus-expanded/manifest.jsonl').write_text(json.dumps({'source':'system/bin/library.dll','sha256':'c'*64,'status':'MANAGED_IL_DECOMPILATION_PENDING'})+'\n')
            managed = run/'managed/system_bin_library.dll'
            managed.mkdir(parents=True)
            (managed/'Example.cs').write_text('class ExampleManaged {}')
            (run/'sdb').mkdir()
            (run/'sdb/manifest.json').write_text(json.dumps({'sha256':'a'*64,'table_manifest':[{'Id':12,'rows':1,'file':'table-12.jsonl'}]}))
            (run/'sdb/verified-table-names.json').write_text(json.dumps({'12':'clientmissions::Mission'}))
            (run/'sdb/table-12.jsonl').write_text(json.dumps({'index':0,'values':['SIN Uplink',469]})+'\n')
            native = run/'native/example'
            native.mkdir(parents=True)
            (native/'summary.json').write_text(json.dumps({'program':'client.exe','sha256':'b'*64,'functions_exported':1,'failed':1}))
            (native/'functions-0.jsonl').write_text(json.dumps({'address':'00400010','name':'FUN_00400010','status':'FAILED','error':'timeout','pseudocode':'','assembly':'00400010 ret'})+'\n')
            report = merger.build(run, run/'search.sqlite')
            self.assertEqual(report['sdb_rows'],1)
            self.assertEqual(report['native_failures'],1)
            connection = sqlite3.connect(run/'search.sqlite')
            try:
                row = connection.execute("SELECT source,sha256 FROM documents WHERE documents MATCH 'Uplink'").fetchone()
                self.assertIn('clientmissions::Mission',row[0])
                self.assertEqual(row[1],'a'*64)
                self.assertEqual(connection.execute("SELECT kind FROM documents WHERE documents MATCH 'timeout'").fetchone()[0],'NATIVE_ASSEMBLY_ONLY')
                self.assertEqual(connection.execute("SELECT sha256 FROM documents WHERE documents MATCH 'ExampleManaged'").fetchone()[0],'c'*64)
            finally:
                connection.close()
            with self.assertRaises(FileExistsError):
                merger.build(run, run/'search.sqlite')

if __name__ == '__main__':
    unittest.main()

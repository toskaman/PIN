import json
from pathlib import Path
import tempfile
import unittest

from Tools.client_knowledge.code_index import build, lookup, function


class CodeIndexTests(unittest.TestCase):
    def test_string_references_reach_exact_functions_and_successful_retry_is_selected(self):
        with tempfile.TemporaryDirectory() as directory:
            run=Path(directory)
            native=run/'native'/'engine'
            native.mkdir(parents=True)
            digest='a'*64
            summary=dict(program='engine.exe',sha256=digest,functions_exported=1)
            (native/'summary.json').write_text(json.dumps(summary))
            record=dict(address='00401000',name='FUN_00401000',status='FAILED',error='timeout',pseudocode='',assembly='RET')
            (native/'functions-0.jsonl').write_text(json.dumps(record)+'\n')
            retry=run/'retry'/'engine'
            retry.mkdir(parents=True)
            (retry/'summary.json').write_text(json.dumps(dict(program='engine.exe',sha256=digest,attempted=1,failed=0)))
            record.update(status='DECOMPILED',error='',pseudocode='void test(void) { return; }')
            (retry/'retry-functions.jsonl').write_text(json.dumps(record)+'\n')
            refs=run/'references'/'engine'
            refs.mkdir(parents=True)
            (refs/'summary.json').write_text(json.dumps(dict(sha256=digest,defined_strings=1,resolved_call_edges=1)))
            (refs/'strings.jsonl').write_text(json.dumps(dict(address='00402000',text='Usage: Game.Test()',references=[dict(function='00401000')]))+'\n')
            (refs/'calls.jsonl').write_text(json.dumps(dict(**{'from':'00401000','to':'00401100'},from_name='test',to_name='other'))+'\n')
            database=run/'code.sqlite'
            report=build(run,database)
            self.assertEqual(report['native_functions'],1)
            self.assertEqual(report['recovered_failures'],1)
            matches=lookup(database,'Game.Test',digest)
            self.assertEqual(matches[0]['references'][0]['function'],'00401000')
            recovered=function(database,digest,'00401000')
            self.assertEqual(recovered['record']['status'],'DECOMPILED')
            self.assertIn('void test',recovered['record']['pseudocode'])
            self.assertEqual(recovered['calls'][0]['to'],'00401100')
            with self.assertRaises(FileExistsError):
                build(run,database)
            with self.assertRaises(KeyError):
                function(database,'b'*64,'00401000')


if __name__ == '__main__':
    unittest.main()

import importlib.util
from pathlib import Path
import tempfile
import unittest
import sqlite3

MODULE = Path(__file__).resolve().parents[2] / 'Tools/client_knowledge/corpus.py'

class CorpusTests(unittest.TestCase):
    def setUp(self):
        spec = importlib.util.spec_from_file_location('client_corpus', MODULE)
        self.corpus = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.corpus)

    def test_bytecode_is_not_claimed_as_source(self):
        self.assertEqual(self.corpus.decode_source(b'\x1bLua\x51\x00abc')[0], 'BYTECODE_NOT_DECOMPILED')
        self.assertEqual(self.corpus.decode_source(b'\x1bLJ\x02abc')[0], 'BYTECODE_NOT_DECOMPILED')
        self.assertEqual(self.corpus.decode_source(b'function ready() end')[0], 'TEXT_EXTRACTED')

    def test_legacy_text_is_searchable_with_explicit_encoding_uncertainty(self):
        status, text = self.corpus.decode_source(b'-- caf\xe9\nGame.SendMissionUiMessage("equip")')
        self.assertEqual(status, 'TEXT_CP1252_UNVERIFIED')
        self.assertIn('café', text)
        self.assertIsNone(self.corpus.decode_source(b'\x00\xff\x01')[1])

    def test_current_files_precede_backups(self):
        with tempfile.TemporaryDirectory() as tmp:
            db = Path(tmp)/'search.sqlite'
            connection = sqlite3.connect(db)
            try:
                connection.execute('CREATE VIRTUAL TABLE documents USING fts5(source UNINDEXED, sha256 UNINDEXED, kind UNINDEXED, content)')
                for source in ('_backups/tutorial.lua', 'system/gui/tutorial.lua'):
                    connection.execute('INSERT INTO documents VALUES(?,?,?,?)', (source, 'a'*64, 'CLIENT_TEXT', 'MissionReward'))
                connection.commit()
            finally:
                connection.close()
            self.assertEqual(self.corpus.search(db, 'MissionReward')[0]['source'], 'system/gui/tutorial.lua')

    def test_binary_assets_remain_in_denominator_and_query_has_provenance(self):
        with tempfile.TemporaryDirectory() as tmp:
            root, out = Path(tmp)/'client', Path(tmp)/'knowledge'
            (root/'system/gui').mkdir(parents=True)
            (root/'system/gui/mission.lua').write_text('function OnMissionReward() return 250 end')
            (root/'system/world.zone').write_bytes(b'\x00\xff\x00\xaa')
            (root/'system/gui/effect.pfx').write_text('<particleSystem name="SINReveal"/>')
            result = self.corpus.build(root, out)
            self.assertEqual(result['files'], 3)
            self.assertFalse(result['all_game_information_recovered'])
            rows = self.corpus.search(out/'knowledge.sqlite', 'OnMissionReward')
            self.assertEqual(rows[0]['source'], 'system/gui/mission.lua')
            self.assertEqual(len(rows[0]['sha256']), 64)
            self.assertTrue((out/'text/system/gui/mission.lua').exists())
            self.assertEqual(self.corpus.search(out/'knowledge.sqlite', 'SINReveal')[0]['source'], 'system/gui/effect.pfx')

    def test_output_cannot_modify_client_and_existing_output_is_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)/'client'
            root.mkdir()
            with self.assertRaises(ValueError):
                self.corpus.build(root, root/'knowledge')
            out = Path(tmp)/'knowledge'
            out.mkdir()
            with self.assertRaises(FileExistsError):
                self.corpus.build(root, out)

if __name__ == '__main__':
    unittest.main()

import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest
import json
import xml.etree.ElementTree as ET
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[2]
SCRIPT = ROOT / 'Tools' / 'release' / 'Initialize-Release.ps1'
SCRIPT_TEXT = SCRIPT.read_text(encoding='utf-8-sig')
LEGACY_FIXED_BACKUP = 'D:/DevBackups/PIN' in SCRIPT_TEXT
POWERSHELL = shutil.which('pwsh') or shutil.which('powershell')


class InitializeReleasePortabilityTests(unittest.TestCase):
    def test_windows_default_backup_uses_user_local_storage(self):
        self.assertNotIn('D:/DevBackups/PIN', SCRIPT_TEXT)
        self.assertIn('$env:LOCALAPPDATA', SCRIPT_TEXT)
        self.assertIn('FirefallReleaseBackups', SCRIPT_TEXT)

    @unittest.skipIf(LEGACY_FIXED_BACKUP, 'legacy default would purge or write the shared D: backup directory')
    def test_windows_default_backup_is_created_under_local_app_data_and_only_saves_server_config(self):
        if not POWERSHELL:
            self.skipTest('PowerShell unavailable')

        with tempfile.TemporaryDirectory() as temporary:
            root = pathlib.Path(temporary)
            release = root / 'release'
            firefall = root / 'Firefall'
            local_app_data = root / 'local-app-data'
            config_path = release / 'GameServer' / 'GameServer.dll.config'
            config_path.parent.mkdir(parents=True)
            firefall.joinpath('system', 'db').mkdir(parents=True)
            (firefall / 'system' / 'db' / 'clientdb.sd2').write_bytes(b'fixture')
            firefall.joinpath('system', 'assetdb').mkdir(parents=True)
            firefall.joinpath('system', 'maps').mkdir(parents=True)
            config_path.write_text(
                '<?xml version="1.0"?><configuration><appSettings>'
                '<add key="StaticDBPath" value="old-db" />'
                '<add key="AssetDBPath" value="old-assets" />'
                '<add key="MapsPath" value="old-maps" />'
                '</appSettings></configuration>',
                encoding='utf-8',
            )
            web_config_path = release / 'WebHostManager' / 'config' / 'appsettings.json'
            web_config_path.parent.mkdir(parents=True)
            web_config_path.write_text(json.dumps({
                'Firefall': {'WebHosts': {
                    'WebHost.ClientApi': {'urls': 'http://127.0.0.1:4402'},
                    'WebHost.WebAsset': {'urls': 'http://127.0.0.1:4401'},
                    'WebHost.Store': {'urls': 'http://127.0.0.1:4406'},
                    'WebHost.Chat': {'urls': 'http://127.0.0.1:4407'},
                    'WebHost.Frontend': {'urls': 'http://127.0.0.1:4405'},
                    'WebHost.CatchAll': {'urls': 'http://127.0.0.1:4499'},
                }},
            }), encoding='utf-8')
            manifest_path = release / 'release-manifest.json'
            manifest_path.write_text(json.dumps({'Initialized': False}), encoding='utf-8')
            user_state = release / 'accounts.json'
            user_state.write_text('{"accounts":[]}', encoding='utf-8')
            script = release / 'Initialize-Release.ps1'
            shutil.copy2(SCRIPT, script)
            env = os.environ.copy()
            env['OS'] = 'Windows_NT'
            env['LOCALAPPDATA'] = str(local_app_data)

            result = subprocess.run(
                [POWERSHELL, '-NoProfile', '-File', str(script), '-FirefallDirectory', str(firefall)],
                check=True,
                capture_output=True,
                text=True,
                env=env,
            )

            backup_dir = local_app_data / 'PIN' / 'FirefallReleaseBackups'
            archives = list(backup_dir.glob('PIN_*.zip'))
            self.assertEqual(len(archives), 1, result.stdout + result.stderr)
            with zipfile.ZipFile(archives[0]) as archive:
                self.assertEqual(
                    {pathlib.PurePosixPath(name).name for name in archive.namelist()},
                    {'GameServer.dll.config', 'appsettings.json', 'release-manifest.json'},
                )
                web_entry = next(name for name in archive.namelist() if pathlib.PurePosixPath(name).name == 'appsettings.json')
                self.assertIn('127.0.0.1', archive.read(web_entry).decode('utf-8-sig'))
            config = ET.parse(config_path).getroot()
            values = {entry.attrib['key']: entry.attrib['value'] for entry in config.findall('./appSettings/add')}
            self.assertEqual(values['StaticDBPath'], str(firefall / 'system' / 'db' / 'clientdb.sd2'))
            self.assertEqual(values['AssetDBPath'], str(firefall / 'system' / 'assetdb'))
            self.assertEqual(values['MapsPath'], str(firefall / 'system' / 'maps'))
            web = json.loads(web_config_path.read_text(encoding='utf-8-sig'))
            self.assertTrue(web['Firefall']['WebHosts']['WebHost.ClientApi']['urls'].startswith('http://127.0.0.1:4402'))
            manifest = json.loads(manifest_path.read_text(encoding='utf-8-sig'))
            self.assertTrue(manifest['Initialized'])
            self.assertEqual(manifest['WebBindAddress'], '127.0.0.1')
            self.assertIn('InitializedAtUtc', manifest)
            self.assertEqual(user_state.read_text(encoding='utf-8'), '{"accounts":[]}')
            self.assertIn(str(backup_dir), result.stdout)

            public_backup = root / 'explicit-backups'
            public = subprocess.run(
                [POWERSHELL, '-NoProfile', '-File', str(script), '-FirefallDirectory', str(firefall),
                 '-BackupDirectory', str(public_backup), '-WebBindAddress', '0.0.0.0'],
                check=True,
                capture_output=True,
                text=True,
                env=env,
            )
            web = json.loads(web_config_path.read_text(encoding='utf-8-sig'))
            self.assertTrue(web['Firefall']['WebHosts']['WebHost.ClientApi']['urls'].startswith('http://0.0.0.0:4402'))
            hosts = web['Firefall']['WebHosts']
            self.assertTrue(hosts['WebHost.WebAsset']['urls'].startswith('http://0.0.0.0:4401'))
            self.assertTrue(hosts['WebHost.Store']['urls'].startswith('http://0.0.0.0:4406'))
            self.assertTrue(hosts['WebHost.Chat']['urls'].startswith('http://127.0.0.1:4407'))
            self.assertTrue(hosts['WebHost.Frontend']['urls'].startswith('http://127.0.0.1:4405'))
            self.assertTrue(hosts['WebHost.CatchAll']['urls'].startswith('http://127.0.0.1:4499'))
            manifest = json.loads(manifest_path.read_text(encoding='utf-8-sig'))
            self.assertEqual(manifest['WebBindAddress'], '0.0.0.0')
            public_archives = list(public_backup.glob('PIN_*.zip'))
            self.assertEqual(len(public_archives), 1, public.stdout + public.stderr)
            with zipfile.ZipFile(public_archives[0]) as archive:
                self.assertEqual(
                    {pathlib.PurePosixPath(name).name for name in archive.namelist()},
                    {'GameServer.dll.config', 'appsettings.json', 'release-manifest.json'},
                )


if __name__ == '__main__':
    unittest.main()

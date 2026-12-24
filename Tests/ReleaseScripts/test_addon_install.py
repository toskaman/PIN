import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]


class AddonInstallationTests(unittest.TestCase):
    def test_reinstall_preserves_layout_and_user_files(self):
        shell = shutil.which('pwsh') or shutil.which('powershell')
        if not shell:
            self.skipTest('PowerShell unavailable')
        text = (ROOT / 'client_patch/Install-ClientPatch.ps1').read_text(encoding='utf-8-sig')
        body = text[text.index('    $addonItems ='):text.index('    Write-Host "[SUCCESS] Addons')]
        with tempfile.TemporaryDirectory() as temporary:
            base = pathlib.Path(temporary)
            source, destination = base / 'source', base / 'destination'
            (source / 'CraftPin/resources').mkdir(parents=True)
            (source / 'CraftPin/CraftPin.xml').write_text('<Component/>')
            (source / 'CraftPin/resources/icon.txt').write_text('resource')
            (destination / 'CraftPin').mkdir(parents=True)
            (destination / 'CraftPin/user.cfg').write_text('preserve')
            script = base / 'install.ps1'
            script.write_text('param($addonsDir, $userAddons)\n$ErrorActionPreference="Stop"\n' + body)
            for _ in range(2):
                subprocess.run([shell, '-NoProfile', '-File', str(script), str(source), str(destination)],
                               check=True, capture_output=True)
            self.assertEqual(sorted(p.relative_to(destination).as_posix() for p in destination.rglob('*') if p.is_file()),
                             ['CraftPin/CraftPin.xml', 'CraftPin/resources/icon.txt', 'CraftPin/user.cfg'])
            self.assertEqual((destination / 'CraftPin/user.cfg').read_text(), 'preserve')


if __name__ == '__main__':
    unittest.main()

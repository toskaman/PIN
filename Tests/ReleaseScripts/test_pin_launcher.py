"""PIN client launcher (Tools/PinLauncher): static guards + optional end-to-end cycle.

The end-to-end part runs Tools/PinLauncher/Test-Launcher.ps1 (install / host change / restore byte-identical /
Steam-verify repair / update detection / legacy exe / unknown exe refusal) when PIN_ORIGINAL_CLIENT_EXE points to
the original prod-1962 FirefallClient.exe and the launcher has been built (Build-ClientPackage.ps1).
"""
import os
import re
import shutil
import subprocess
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
LAUNCHER = ROOT / "Tools" / "PinLauncher"
LEGACY_PATCHER = ROOT / "client_patch" / "Firefall_Game_Files" / "system" / "bin" / "Patch-FirefallClientBinary.ps1"


def _engine() -> str:
    return (LAUNCHER / "PatchEngine.cs").read_text(encoding="utf-8")


def test_exe_byte_table_matches_the_legacy_binary_patcher():
    legacy = {int(o, 16): int(v, 16) for o, v in re.findall(r"\$bytes\[(0x[0-9A-Fa-f]+)\]\s*=\s*(0x[0-9A-Fa-f]+)", LEGACY_PATCHER.read_text(encoding="utf-8"))}
    table = {int(o, 16): (int(a, 16), int(b, 16)) for o, a, b in re.findall(r"\{\s*(0x[0-9A-F]+),\s*(0x[0-9A-F]+),\s*(0x[0-9A-F]+)\s*\}", _engine())}
    assert len(legacy) == 8 and set(table) == set(legacy)
    for offset, patched in legacy.items():
        original, launcher_patched = table[offset]
        assert launcher_patched == patched
        assert original != patched


def test_known_hashes_match_the_legacy_patcher():
    legacy = LEGACY_PATCHER.read_text(encoding="utf-8")
    engine = _engine()
    for name in ("expectedOriginalHash", "expectedPatchedHash"):
        value = re.search(name + r'\s*=\s*"([0-9A-F]{64})"', legacy).group(1)
        assert value in engine


def test_package_never_ships_the_red5_exe_or_testdrive_files():
    build = (LAUNCHER / "Build-ClientPackage.ps1").read_text(encoding="utf-8")
    assert "system\\bin\\FirefallClient.exe" in build
    assert "PINTestDrive" in build and "throw" in build


def test_launcher_targets_net48_and_does_not_inherit_server_build_settings():
    project = (LAUNCHER / "PinLauncher.csproj").read_text(encoding="utf-8")
    assert "<TargetFramework>net48</TargetFramework>" in project and "<UseWPF>true</UseWPF>" in project
    props = (LAUNCHER / "Directory.Build.props").read_text(encoding="utf-8")
    assert "<TargetFramework>" not in props and "<Import" not in props


def test_restore_is_backed_by_a_manifest_and_verified_hashes():
    engine = _engine()
    assert '"_PIN_Backup"' in engine
    assert "Restore could not be verified" in engine
    assert "Backup could not be verified" in engine


@pytest.mark.skipif(os.name != "nt" or not os.environ.get("PIN_ORIGINAL_CLIENT_EXE"), reason="needs Windows and PIN_ORIGINAL_CLIENT_EXE")
def test_full_patch_restore_cycle(tmp_path):
    exe = LAUNCHER / "bin" / "Release" / "net48" / "PIN-Launcher.exe"
    if not exe.exists():
        pytest.skip("launcher not built (run Tools/PinLauncher/Build-ClientPackage.ps1)")
    result = subprocess.run(
        [shutil.which("powershell") or "powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
         str(LAUNCHER / "Test-Launcher.ps1"), "-OriginalExe", os.environ["PIN_ORIGINAL_CLIENT_EXE"],
         "-WorkDir", str(tmp_path / "work")],
        capture_output=True, text=True, timeout=600)
    assert result.returncode == 0, result.stdout + result.stderr
    assert "0 failed" in result.stdout


def test_launcher_ui_is_english_only():
    accented = re.compile(r"[éèàçùâêîôûÉÈÀ«»]")
    for name in ("MainWindow.xaml", "MainWindow.xaml.cs", "PatchEngine.cs", "Program.cs", "PlayerReadme.txt"):
        text = (LAUNCHER / name).read_text(encoding="utf-8")
        assert not accented.search(text), name


def test_bundled_fonts_ship_with_their_licenses():
    fonts = LAUNCHER / "Fonts"
    assert (fonts / "OFL-Unbounded.txt").exists() and (fonts / "OFL-Geist.txt").exists()
    assert list(fonts.glob("Unbounded-*.ttf")) and list(fonts.glob("Geist-*.ttf"))

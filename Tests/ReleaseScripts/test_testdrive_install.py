"""client_testdrive/Install-TestDrive.ps1 (2026-10-03): installs the in-client agent into a Firefall test
installation and removes exactly what it installed, restoring anything it replaced.
Requires PowerShell (pwsh, or Windows PowerShell); skipped otherwise.
"""
import hashlib
import shutil
import subprocess
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[2]
SOURCE = REPO / "client_testdrive"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")

pytestmark = pytest.mark.skipif(POWERSHELL is None, reason="PowerShell not available")

AGENT_FILES = sorted(
    "system/" + p.relative_to(SOURCE / "system").as_posix() for p in (SOURCE / "system").rglob("*") if p.is_file())


def make_firefall(root: Path) -> Path:
    (root / "system" / "bin").mkdir(parents=True)
    (root / "system" / "bin" / "FirefallClient.exe").write_bytes(b"MZ")
    (root / "system" / "gui" / "components" / "MainUI" / "HUD").mkdir(parents=True)
    (root / "system" / "gui" / "components" / "MainUI" / "HUD" / "Keep.lua").write_text("-- untouched", encoding="utf-8")
    (root / "system" / "gui" / "lib").mkdir(parents=True)
    (root / "system" / "gui" / "lib" / "lib_PINTestDrive.lua").write_text("-- an older agent", encoding="utf-8")
    return root


def install(firefall: Path, *extra: str):
    proc = subprocess.run([POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                           str(SOURCE / "Install-TestDrive.ps1"), "-FirefallPath", str(firefall), *extra],
                          capture_output=True, text=True, timeout=120)
    return proc.returncode, proc.stdout + proc.stderr


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def test_install_check_and_uninstall_round_trip(tmp_path):
    firefall = make_firefall(tmp_path / "Firefall")
    assert AGENT_FILES and "system/gui/lib/lib_PINTestDrive.lua" in AGENT_FILES

    code, out = install(firefall, "-CheckOnly")
    assert code == 2, out

    code, out = install(firefall)
    assert code == 0, out
    for rel in AGENT_FILES:
        assert digest(firefall / rel) == digest(SOURCE / rel), rel
    assert (firefall / "_backups" / "testdrive" / "manifest.json").is_file()
    code, out = install(firefall, "-CheckOnly")
    assert code == 0 and "installed and current" in out, out

    # A second install keeps the backup of the original file, not of our own copy.
    code, out = install(firefall)
    assert code == 0, out

    code, out = install(firefall, "-Uninstall")
    assert code == 0, out
    lib = firefall / "system" / "gui" / "lib" / "lib_PINTestDrive.lua"
    assert lib.read_text(encoding="utf-8") == "-- an older agent", "the replaced file is restored"
    for rel in AGENT_FILES:
        if rel != "system/gui/lib/lib_PINTestDrive.lua":
            assert not (firefall / rel).exists(), rel
    assert not (firefall / "system" / "gui" / "components" / "MainUI" / "TestDrive").exists(), "created folders removed"
    assert (firefall / "system" / "gui" / "components" / "MainUI" / "HUD" / "Keep.lua").is_file(), "game files untouched"
    assert not (firefall / "_backups" / "testdrive" / "manifest.json").exists()


def test_uninstall_keeps_files_changed_after_install(tmp_path):
    firefall = make_firefall(tmp_path / "Firefall")
    assert install(firefall)[0] == 0
    changed = firefall / "system" / "gui" / "components" / "MainUI" / "TestDrive" / "PINTestDrive" / "PINTestDrive.lua"
    changed.write_text("-- edited by hand", encoding="utf-8")
    code, out = install(firefall, "-Uninstall")
    assert code == 0 and "Keeping" in out, out
    assert changed.read_text(encoding="utf-8") == "-- edited by hand"


def test_missing_firefall_fails_cleanly(tmp_path):
    code, out = install(tmp_path / "nowhere")
    assert code == 1 and "Firefall installation not found" in out, out


def test_wrong_explicit_path_never_falls_back_to_another_install(tmp_path, monkeypatch):
    real = make_firefall(tmp_path / "RealFirefall")
    monkeypatch.setenv("PIN_FIREFALL_DIR", str(real))
    code, out = install(tmp_path / "Typo")
    assert code == 1 and "Firefall installation not found" in out, out
    assert (real / "system" / "gui" / "lib" / "lib_PINTestDrive.lua").read_text(encoding="utf-8") == "-- an older agent"
    assert not (real / "_backups").exists()


def test_reinstall_backs_up_a_file_changed_since_the_first_install(tmp_path):
    firefall = make_firefall(tmp_path / "Firefall")
    assert install(firefall)[0] == 0
    lib = firefall / "system" / "gui" / "lib" / "lib_PINTestDrive.lua"
    lib.write_text("-- patched by hand after the install", encoding="utf-8")
    assert install(firefall)[0] == 0
    assert digest(lib) == digest(SOURCE / "system" / "gui" / "lib" / "lib_PINTestDrive.lua")
    code, out = install(firefall, "-Uninstall")
    assert code == 0, out
    assert lib.read_text(encoding="utf-8") == "-- patched by hand after the install", "the newer file is not lost"

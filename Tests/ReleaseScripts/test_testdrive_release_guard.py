"""Release guard for TestDrive (2026-10-03).

The TestDrive hub and the in-client test agent are development tools. These tests run the real
Tools/release-preflight.ps1 against throwaway source and package trees and check that it blocks a release
when the hub is enabled (config or environment) or when the agent appears in player files.
Requires PowerShell (pwsh, or Windows PowerShell); skipped otherwise.
"""
import os
import shutil
import subprocess
import zipfile
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[2]
PREFLIGHT = REPO / "Tools" / "release-preflight.ps1"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")

pytestmark = pytest.mark.skipif(POWERSHELL is None, reason="PowerShell not available")

CONFIG = """<?xml version="1.0" encoding="utf-8"?>
<configuration>
    <appSettings>
        <add key="AdminCommandsForEveryone" value="false"/>
        <add key="EnableLocalAdminCommandBridge" value="false"/>
{extra}
    </appSettings>
</configuration>
"""


def make_tree(root: Path, package: bool, extra: str = "") -> Path:
    (root / "ServerData").mkdir(parents=True)
    (root / "ServerData" / "accounts.json").write_text(
        '{"Mode":"strict","ClaimUnownedCharacters":false,"Accounts":[]}', encoding="utf-8")
    if package:
        config = root / "GameServer" / "GameServer.dll.config"
    else:
        config = root / "UdpHosts" / "GameServer" / "App.config"
        (root / "client_patch" / "Addons" / "MPU").mkdir(parents=True)
        (root / "client_patch" / "Addons" / "MPU" / "MPU.lua").write_text("-- addon", encoding="utf-8")
    config.parent.mkdir(parents=True, exist_ok=True)
    config.write_text(CONFIG.format(extra=extra), encoding="utf-8")
    (root / "Tools").mkdir(exist_ok=True)
    shutil.copy(PREFLIGHT, root / "Tools" / "release-preflight.ps1")
    return root


def run(root: Path, package: bool, env_extra=None):
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("PIN_TESTDRIVE")}
    env.update(env_extra or {})
    args = [POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            str(root / "Tools" / "release-preflight.ps1"), "-Root", str(root)]
    if package:
        args.append("-Package")
    proc = subprocess.run(args, capture_output=True, text=True, env=env, timeout=120)
    return proc.returncode, proc.stdout + proc.stderr


def finding(output: str, name: str) -> str:
    for line in output.splitlines():
        if line.strip().startswith(name):
            return line
    raise AssertionError(f"finding '{name}' missing from:\n{output}")


def test_source_tree_passes_when_testdrive_is_off(tmp_path):
    root = make_tree(tmp_path / "src", package=False, extra='        <add key="EnableTestDrive" value="false"/>')
    code, out = run(root, package=False)
    assert "PASS" in finding(out, "TestDrive hub"), out
    assert "PASS" in finding(out, "TestDrive client agent"), out
    assert code == 0, out


def test_missing_key_counts_as_disabled(tmp_path):
    root = make_tree(tmp_path / "src", package=False)
    code, out = run(root, package=False)
    assert "PASS" in finding(out, "TestDrive hub"), out
    assert code == 0, out


@pytest.mark.parametrize("value", ["true", "True"])
def test_enabled_hub_blocks(tmp_path, value):
    root = make_tree(tmp_path / "src", package=False, extra=f'        <add key="EnableTestDrive" value="{value}"/>')
    code, out = run(root, package=False)
    assert "BLOCK" in finding(out, "TestDrive hub"), out
    assert code == 1, out


def test_non_loopback_bind_blocks(tmp_path):
    root = make_tree(tmp_path / "src", package=False, extra='        <add key="TestDriveBindAddress" value="0.0.0.0"/>')
    code, out = run(root, package=False)
    assert "BLOCK" in finding(out, "TestDrive bind"), out
    assert code == 1, out


@pytest.mark.parametrize("value", ["1", "true"])
def test_environment_variable_blocks(tmp_path, value):
    root = make_tree(tmp_path / "src", package=False)
    code, out = run(root, package=False, env_extra={"PIN_TESTDRIVE_ENABLE": value})
    assert "BLOCK" in finding(out, "TestDrive environment"), out
    assert code == 1, out


def test_agent_in_client_patch_folder_blocks(tmp_path):
    root = make_tree(tmp_path / "src", package=False)
    lib = root / "client_patch" / "Firefall_Game_Files" / "system" / "gui" / "lib"
    lib.mkdir(parents=True)
    (lib / "lib_PINTestDrive.lua").write_text("-- agent", encoding="utf-8")
    code, out = run(root, package=False)
    line = finding(out, "TestDrive client agent")
    assert "BLOCK" in line and "lib_PINTestDrive.lua" in line, out
    assert code == 1, out


def test_agent_in_client_patch_archive_blocks(tmp_path):
    root = make_tree(tmp_path / "src", package=False)
    with zipfile.ZipFile(root / "Firefall_Client_Patch_PIN.zip", "w") as z:
        z.writestr("Addons/MPU/MPU.lua", "-- addon")
        z.writestr("Firefall_Game_Files/system/gui/components/MainUI/TestDrive/PINTestDrive/PINTestDrive.xml", "<Component/>")
    code, out = run(root, package=False)
    line = finding(out, "TestDrive client agent")
    assert "BLOCK" in line and "Firefall_Client_Patch_PIN.zip!" in line, out
    assert code == 1, out


def test_agent_installer_in_client_patch_blocks(tmp_path):
    root = make_tree(tmp_path / "src", package=False)
    (root / "client_patch" / "Install-TestDrive.ps1").write_text("# installer", encoding="utf-8")
    code, out = run(root, package=False)
    line = finding(out, "TestDrive client agent")
    assert "BLOCK" in line and "Install-TestDrive.ps1" in line, out
    assert code == 1, out


def test_source_tree_agent_folder_is_not_player_files(tmp_path):
    """client_testdrive/ and the orchestrator live in the source tree; only client_patch/ is shipped to players."""
    root = make_tree(tmp_path / "src", package=False)
    lib = root / "client_testdrive" / "system" / "gui" / "lib"
    lib.mkdir(parents=True)
    (lib / "lib_PINTestDrive.lua").write_text("-- agent", encoding="utf-8")
    (root / "client_testdrive" / "Install-TestDrive.ps1").write_text("# installer", encoding="utf-8")
    (root / "Tools" / "testdrive").mkdir(parents=True)
    (root / "Tools" / "testdrive" / "__main__.py").write_text("# orchestrator", encoding="utf-8")
    code, out = run(root, package=False)
    assert "PASS" in finding(out, "TestDrive client agent"), out
    assert code == 0, out


def test_clean_archive_passes(tmp_path):
    root = make_tree(tmp_path / "src", package=False)
    with zipfile.ZipFile(root / "client_patch" / "Firefall_Client_Patch_PIN.zip", "w") as z:
        z.writestr("Addons/MPU/MPU.lua", "-- addon")
    code, out = run(root, package=False)
    assert "PASS" in finding(out, "TestDrive client agent"), out
    assert code == 0, out


def test_package_with_agent_blocks_and_package_config_is_checked(tmp_path):
    root = make_tree(tmp_path / "pkg", package=True, extra='        <add key="EnableTestDrive" value="true"/>')
    stray = root / "extras" / "PINTestDriveLogin.lua"
    stray.parent.mkdir(parents=True)
    stray.write_text("-- agent", encoding="utf-8")
    code, out = run(root, package=True)
    assert "BLOCK" in finding(out, "TestDrive hub"), out
    line = finding(out, "TestDrive client agent")
    assert "BLOCK" in line and "PINTestDriveLogin.lua" in line, out
    assert code == 1, out


def test_launchers_and_packager_keep_testdrive_off():
    """Static checks on the scripts that build and start a public package."""
    packager = (REPO / "Tools" / "package-release.ps1").read_text(encoding="utf-8")
    assert "'EnableTestDrive' { $setting.value = 'false' }" in packager
    for launcher in ("Start-Release.ps1", "Smoke-Release.ps1"):
        text = (REPO / "Tools" / "release" / launcher).read_text(encoding="utf-8")
        assert "PIN_TESTDRIVE*" in text and "Remove-Item -LiteralPath \"Env:$($variable.Name)\"" in text, launcher
    default_config = (REPO / "UdpHosts" / "GameServer" / "App.Default.config").read_text(encoding="utf-8-sig")
    assert '<add key="EnableTestDrive" value="false"/>' in default_config

@pytest.mark.parametrize("package", [False, True])
def test_mcp_server_in_player_files_blocks(tmp_path, package):
    root = make_tree(tmp_path / "tree", package=package)
    folder = root / ("extras" if package else "client_patch")
    folder.mkdir(exist_ok=True)
    (folder / "mcp_server.py").write_text("# developer MCP server", encoding="utf-8")
    code, out = run(root, package=package)
    assert "BLOCK" in finding(out, "TestDrive client agent") and "mcp_server.py" in out
    assert code == 1, out


def test_mcp_server_in_client_archive_blocks(tmp_path):
    root = make_tree(tmp_path / "src", package=False)
    with zipfile.ZipFile(root / "Firefall_Client_Patch_PIN.zip", "w") as archive:
        archive.writestr("Tools/testdrive/mcp_server.py", "# developer MCP server")
    code, out = run(root, package=False)
    assert "BLOCK" in finding(out, "TestDrive client agent") and "mcp_server.py" in out
    assert code == 1, out

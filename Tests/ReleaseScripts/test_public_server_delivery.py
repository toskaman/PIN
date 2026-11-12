from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


def test_windows_release_launcher_uses_the_published_apphosts():
    launcher = (ROOT / "Tools" / "release" / "Start-Release.ps1").read_text(encoding="utf-8")
    smoke = (ROOT / "Tools" / "release" / "Smoke-Release.ps1").read_text(encoding="utf-8")

    assert '"$name.exe"' in launcher
    assert '"$Component/$Component.exe"' in launcher
    assert '"$name.exe"' in smoke


def test_public_firewall_helper_targets_both_source_and_portable_release_layouts():
    firewall = (ROOT / "Tools" / "Configure-PublicFirewall.ps1").read_text(encoding="utf-8")
    packager = (ROOT / "Tools" / "package-release.ps1").read_text(encoding="utf-8")

    assert "release-manifest.json" in firewall
    for name in ("WebHostManager", "MatrixServer", "GameServer"):
        assert f"{name}.exe" in firewall
    assert "Configure-PublicFirewall.ps1" in packager


def test_package_initializer_can_prepare_public_web_binding_with_delta_backup():
    initializer = (ROOT / "Tools" / "release" / "Initialize-Release.ps1").read_text(encoding="utf-8")

    assert "WebBindAddress" in initializer
    assert "127.0.0.1" in initializer
    assert "appsettings.json" in initializer
    assert "Compress-Archive" in initializer


def test_release_guide_lists_only_required_public_ports_and_firewall_step():
    guide = (ROOT / "Tools" / "release" / "RELEASE.md").read_text(encoding="utf-8")

    for port in ("4400", "4401", "4402", "4403", "4406", "4408", "4410", "25000", "25001"):
        assert port in guide
    assert "Configure-PublicFirewall.ps1" in guide
    assert "-WebBindAddress 0.0.0.0" in guide
    assert "4407" in guide


def test_client_patch_templates_include_rewritable_virtual_texture_endpoint():
    for relative in (
        "client_patch/Firefall_Game_Files/firefall.ini",
        "client_patch/Firefall_Game_Files/system/bin/firefall.ini",
    ):
        ini = (ROOT / relative).read_text(encoding="utf-8")
        assert 'VTRemotePath = "http://localhost:4401/vtex/%ENVMNEMONIC%-%BUILDNUM%/static.vtex"' in ini


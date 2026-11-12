from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


def test_smoke_checks_only_logs_from_services_started_by_this_run():
    smoke = (ROOT / "Tools" / "release" / "Smoke-Release.ps1").read_text(encoding="utf-8")

    for service in ("WebHostManager", "MatrixServer"):
        for stream in ("stdout", "stderr"):
            assert f"{service}.{stream}.log" in smoke

    assert "$startupLogs" in smoke
    assert "Get-ChildItem -LiteralPath $logs.FullName -File" not in smoke

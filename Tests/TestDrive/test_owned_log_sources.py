"""Current MCP-owned run must never be confused with historical log files."""
from types import SimpleNamespace

import pytest

from Tools.testdrive import mcp_server as mcp


@pytest.fixture(autouse=True)
def isolated_log_sources(monkeypatch, tmp_path):
    monkeypatch.setattr(mcp, "ROOT", tmp_path)
    monkeypatch.setattr(mcp, "_stack", None)
    monkeypatch.setattr(mcp, "CLIENT_LOG", tmp_path / "console.log")
    for which in ("server", "matrix", "client"):
        monkeypatch.delenv(f"PIN_{which.upper()}_LOG_PATH", raising=False)


def historical_log(tmp_path, which):
    path = tmp_path / ("console.log" if which == "client" else f"logs/{'master' if which == 'server' else 'matrix'}_old.log")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text("historical unrelated session", encoding="utf-8")
    return path


@pytest.mark.parametrize("which,filename", [
    ("server", "gameserver.stdout.log"),
    ("matrix", "matrix.stdout.log"),
    ("client", "client.stdout.log"),
])
def test_owned_run_wins_even_when_historical_file_is_newer(tmp_path, monkeypatch, which, filename):
    import os
    old = historical_log(tmp_path, which)
    artifacts = tmp_path / "owned/processes"
    artifacts.mkdir(parents=True)
    current = artifacts / filename
    current.write_text("current --testdrive_token=private", encoding="utf-8")
    os.utime(current, ns=(100, 100))
    os.utime(old, ns=(200, 200))
    monkeypatch.setattr(mcp, "_stack", SimpleNamespace(artifacts=artifacts, client_log_name="client.stdout.log"))
    assert mcp.t_logs({"which": which}) == "current --testdrive_token=[REDACTED]"


def test_owned_client_follows_restart_name(tmp_path, monkeypatch):
    historical_log(tmp_path, "client")
    artifacts = tmp_path / "owned"
    artifacts.mkdir()
    (artifacts / "client.stdout.log").write_text("first client", encoding="utf-8")
    (artifacts / "client.2.stdout.log").write_text("reconnected client", encoding="utf-8")
    monkeypatch.setattr(mcp, "_stack", SimpleNamespace(artifacts=artifacts, client_log_name="client.2.stdout.log"))
    assert mcp.t_logs({"which": "client"}) == "reconnected client"


@pytest.mark.parametrize("which,filename", [
    ("server", "gameserver.stdout.log"),
    ("matrix", "matrix.stdout.log"),
    ("client", "client.3.stdout.log"),
])
def test_missing_owned_log_never_reads_history(tmp_path, monkeypatch, which, filename):
    historical_log(tmp_path, which)
    artifacts = tmp_path / "owned"
    monkeypatch.setattr(mcp, "_stack", SimpleNamespace(artifacts=artifacts, client_log_name="client.3.stdout.log"))
    result = mcp.t_logs({"which": which})
    assert "historical" not in result
    assert "owned" in result.lower()
    assert filename in result


@pytest.mark.parametrize("which", ["server", "matrix", "client"])
def test_owned_stack_without_artifacts_never_reads_history(tmp_path, monkeypatch, which):
    historical_log(tmp_path, which)
    monkeypatch.setattr(mcp, "_stack", SimpleNamespace(artifacts=None, client_log_name="client.stdout.log"))
    result = mcp.t_logs({"which": which})
    assert "historical" not in result
    assert "owned" in result.lower()
    assert "artifacts" in result.lower()


@pytest.mark.parametrize("which", ["server", "matrix", "client"])
def test_explicit_override_wins_over_owned_source(tmp_path, monkeypatch, which):
    override = tmp_path / "explicit.log"
    override.write_text("chosen ?password=private", encoding="utf-8")
    monkeypatch.setenv(f"PIN_{which.upper()}_LOG_PATH", str(override))
    monkeypatch.setattr(mcp, "_stack", SimpleNamespace(artifacts=tmp_path / "missing", client_log_name="client.stdout.log"))
    assert mcp.t_logs({"which": which}) == "chosen ?password=[REDACTED]"


@pytest.mark.parametrize("which", ["server", "matrix", "client"])
def test_historical_fallback_only_without_owned_stack(tmp_path, which):
    historical_log(tmp_path, which)
    assert mcp.t_logs({"which": which}) == "historical unrelated session"


def test_owned_log_keeps_tail_filter_and_redaction(tmp_path, monkeypatch):
    artifacts = tmp_path / "owned"
    artifacts.mkdir()
    (artifacts / "gameserver.stdout.log").write_text(
        "hit old\nmiss\nHIT ?token=private\nhit latest\n", encoding="utf-8")
    monkeypatch.setattr(mcp, "_stack", SimpleNamespace(artifacts=artifacts, client_log_name="client.stdout.log"))
    assert mcp.t_logs({"which": "server", "lines": 2, "grep": "hit"}) == "HIT ?token=[REDACTED]\nhit latest"

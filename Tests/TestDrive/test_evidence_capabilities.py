"""Regression specifications for local evidence and static capability reporting.

These tests use only temporary artifacts and fake clocks/triggers; no game,
server, MCP transport, screen capture utility or live network is invoked.
"""
import base64
import hashlib
import json
import os
from pathlib import Path
import struct
import zlib

import pytest
from Tools.testdrive import evidence as ev


def test_capability_manifest_requires_runtime_native_input_verification():
    from Tools.testdrive.mcp_server import t_qa_capabilities
    report = t_qa_capabilities({})
    assert report['validation'] == 'STATIC_ONLY_NOT_RUNTIME_CERTIFIED'
    assert report['all_release_tests_executable'] is False
    assert report['tests_executed_by_this_audit'] is False
    native = report['native_input']
    assert native['implemented_backend'] == 'Windows SendInput hardware scan codes and relative mouse'
    assert native['runtime_verified'] is False
    assert native['concurrent_foreground_clients_supported'] is False
    assert 'snapshot' in native['required_verification']
    assert 'game_capture' in native['required_verification']
    assert report['capture']['runtime_verified'] is False
    assert report['capture']['backends'] == ['printwindow', 'desktop']
    assert 'same-server-tick input barrier' in report['not_available']
    assert 'per-shot measured RTT and rewind decision trace' in report['not_available']
    assert 'verified native keyboard/mouse per client' not in report['not_available']


def png(width=2, height=3):
    def chunk(kind, content):
        return (struct.pack('>I', len(content)) + kind + content
                + struct.pack('>I', zlib.crc32(kind + content) & 0xffffffff))
    header = struct.pack('>IIBBBBB', width, height, 8, 2, 0, 0, 0)
    pixels = b''.join(b'\0' + b'\0\0\0' * width for _ in range(height))
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', header)
            + chunk(b'IDAT', zlib.compress(pixels)) + chunk(b'IEND', b''))


def fake_clock(monkeypatch):
    now = [0.0]
    monkeypatch.setattr(ev.time, 'monotonic', lambda: now[0])
    monkeypatch.setattr(ev.time, 'sleep', lambda delay: now.__setitem__(0, now[0] + delay))


def test_incremental_log_cursor_and_credentials(tmp_path):
    log = tmp_path / 'client.log'
    log.write_bytes(b'frame 1\npassword=very-secret\n')
    first = ev.read_log_chunk(log, max_bytes=128)
    assert first['redacted'] and 'very-secret' not in first['text']
    assert first['cursor']['offset'] == log.stat().st_size
    json.dumps(first['cursor'])
    with log.open('ab') as stream:
        stream.write(b'frame 2\n')
    second = ev.read_log_chunk(log, first['cursor'])
    assert second['text'] == 'frame 2\n'
    assert not second['gap_detected']
    assert ev.read_log_chunk(log, second['cursor'])['text'] == ''


def test_incomplete_secret_line_is_withheld(tmp_path):
    log = tmp_path / 'server.log'
    log.write_bytes(b'ok\ntoken=part')
    first = ev.read_log_chunk(log)
    assert first['text'] == 'ok\n'
    assert first['pending_incomplete_line']
    with log.open('ab') as stream:
        stream.write(b'ial-secret\n')
    second = ev.read_log_chunk(log, first['cursor'])
    assert 'part' not in second['text'] and second['redacted']


def test_oversized_lines_are_dropped_without_leaking_suffix(tmp_path):
    log = tmp_path / 'server.log'
    log.write_bytes(b'token=' + b's' * 30 + b'\nnormal\n')
    cursor = None
    messages = []
    dropped = 0
    for _ in range(10):
        result = ev.read_log_chunk(log, cursor, max_bytes=16)
        cursor = result['cursor']
        messages.append(result['text'])
        dropped += result['dropped_bytes']
        if not result['has_more']:
            break
    assert ''.join(messages) == 'normal\n'
    assert dropped == 37


def test_rotation_truncation_and_same_inode_rewrite(tmp_path):
    log = tmp_path / 'client.log'
    log.write_bytes(b'oldline\n')
    cursor = ev.read_log_chunk(log)['cursor']
    log.write_bytes(b'rewrite\nextra\n')
    rewritten = ev.read_log_chunk(log, cursor)
    assert rewritten['truncated'] and rewritten['gap_detected']
    assert rewritten['text'].startswith('rewrite')
    log.write_bytes(b'x\n')
    smaller = ev.read_log_chunk(log, rewritten['cursor'])
    assert smaller['truncated']
    log.rename(tmp_path / 'old.log')
    log.write_bytes(b'new\n')
    rotated = ev.read_log_chunk(log, smaller['cursor'])
    assert rotated['rotated'] and rotated['text'] == 'new\n'


def test_log_cursor_cannot_cross_client_paths(tmp_path):
    one, two = tmp_path / 'one.log', tmp_path / 'two.log'
    one.write_bytes(b'a\n')
    two.write_bytes(b'b\n')
    with pytest.raises(ValueError, match='different log path'):
        ev.read_log_chunk(two, ev.read_log_chunk(one)['cursor'])


@pytest.mark.parametrize('size', [0, -1, True, 1.5, ev.MAX_LOG_BYTES + 1])
def test_log_byte_limits(tmp_path, size):
    with pytest.raises(ValueError):
        ev.read_log_chunk(tmp_path / 'unused', max_bytes=size)


@pytest.mark.parametrize('source', [
    'Authorization: Bearer very-secret', 'Authorization: Basic very-secret',
    'password="very-secret"', 'api_key=very-secret',
    'https://user:very-secret@example.org', '"access_token": "very-secret"',
    'Cookie: a=first; session=very-secret', 'Set-Cookie: session=very-secret; Path=/',
])
def test_common_credentials_redacted(source):
    assert 'very-secret' not in ev.redact_credentials(source)


def test_image_evidence_digest_and_mcp_content(tmp_path):
    path = tmp_path / 'capture.png'
    raw = png()
    path.write_bytes(raw)
    result = ev.file_evidence(path, allowed_roots=[tmp_path], include_base64=True)
    assert (result['width'], result['height']) == (2, 3)
    assert result['sha256'] == hashlib.sha256(raw).hexdigest()
    assert base64.b64decode(result['image_content']['data']) == raw
    assert result['validation'] == 'image_header_only'
    assert result['reviewed'] is False


def test_generic_file_evidence_does_not_claim_image(tmp_path):
    path = tmp_path / 'trace.json'
    path.write_bytes(b'{"seq":1}')
    result = ev.file_evidence(path, require_image=False)
    assert result['validation'] == 'file_digest_only'
    assert 'image_content' not in result
    with pytest.raises(ValueError):
        ev.file_evidence(path, require_image=False, include_base64=True)


@pytest.mark.parametrize('raw', [b'', b'not an image', b'\x89PNG\r\n\x1a\n',
                                 b'\xff\xd8\xff\xc0\0\x11'])
def test_invalid_or_empty_images_rejected(tmp_path, raw):
    path = tmp_path / 'capture.png'
    path.write_bytes(raw)
    with pytest.raises(ValueError):
        ev.file_evidence(path)


def test_png_checksum_rejected(tmp_path):
    path = tmp_path / 'capture.png'
    raw = bytearray(png())
    raw[29] ^= 1
    path.write_bytes(raw)
    with pytest.raises(ValueError, match='checksum'):
        ev.file_evidence(path)


def test_jpeg_sof_dimensions():
    # Header-only fixture intentionally cannot establish decoded visual validity.
    raw = b'\xff\xd8\xff\xc0\0\x0b\x08\0\x03\0\x02\x01\x01\x11\0'
    assert ev.image_dimensions(raw) == (2, 3, 'image/jpeg')


def test_size_and_directory_escape_rejected(tmp_path):
    permitted = tmp_path / 'client1'
    permitted.mkdir()
    path = tmp_path / 'client2.png'
    path.write_bytes(png())
    with pytest.raises(ValueError, match='escapes'):
        ev.file_evidence(path, allowed_roots=[permitted])
    with pytest.raises(ValueError, match='byte limit'):
        ev.file_evidence(path, max_bytes=8)


def test_symlink_escape_rejected(tmp_path):
    permitted = tmp_path / 'client1'
    permitted.mkdir()
    outside = tmp_path / 'client2.png'
    outside.write_bytes(png())
    link = permitted / 'capture.png'
    try:
        link.symlink_to(outside)
    except OSError:
        pytest.skip('Platform does not permit unprivileged symlinks')
    with pytest.raises(ValueError, match='escapes'):
        ev.file_evidence(link, allowed_roots=[permitted])


def test_capture_accepts_only_fresh_stable_artifact(tmp_path, monkeypatch):
    fake_clock(monkeypatch)
    stale = tmp_path / 'stale.png'
    stale.write_bytes(png())
    fresh = tmp_path / 'fresh.png'
    def trigger():
        fresh.write_bytes(png(4, 5))
        return {'accepted': True}
    result = ev.acquire_screenshot(trigger, [tmp_path], timeout_seconds=1)
    assert result['evidence']['path'] == str(fresh.resolve())
    assert result['fresh'] and result['stable'] and not result['reviewed']


def test_capture_rejects_stale_files_even_if_trigger_accepts(tmp_path, monkeypatch):
    fake_clock(monkeypatch)
    (tmp_path / 'old.png').write_bytes(png())
    with pytest.raises(TimeoutError, match='No fresh'):
        ev.acquire_screenshot(lambda: {'accepted': True}, [tmp_path], timeout_seconds=1)


def test_capture_rejects_invalid_fresh_artifacts(tmp_path, monkeypatch):
    fake_clock(monkeypatch)
    def trigger():
        (tmp_path / 'bad.png').write_bytes(b'not an image')
    with pytest.raises(TimeoutError, match='image header'):
        ev.acquire_screenshot(trigger, [tmp_path], timeout_seconds=1)


@pytest.mark.parametrize('timeout', [0, -1, 61, float('inf'), float('nan'), True])
def test_invalid_capture_timeout_never_calls_trigger(tmp_path, timeout):
    called = []
    with pytest.raises(ValueError):
        ev.acquire_screenshot(lambda: called.append(True), [tmp_path], timeout_seconds=timeout)
    assert called == []


def test_directory_inventory_is_bounded(tmp_path):
    for index in range(3):
        (tmp_path / f'{index}.txt').write_text('x')
    with pytest.raises(ValueError, match='too many entries'):
        ev._snapshot([tmp_path], max_files=2)

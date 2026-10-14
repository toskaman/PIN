"""Wait for existing jobs, then publish a verified final snapshot, never a false completeness claim."""
import argparse
import ctypes
import json
from pathlib import Path
import sqlite3
import time

from coverage_snapshot import snapshot
from merge_search import build


def process_exited(pid):
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.OpenProcess.argtypes = [ctypes.c_uint32, ctypes.c_int, ctypes.c_uint32]
    kernel.OpenProcess.restype = ctypes.c_void_p
    kernel.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
    kernel.WaitForSingleObject.restype = ctypes.c_uint32
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    handle = kernel.OpenProcess(0x100000, False, pid)
    if not handle:
        if ctypes.get_last_error() == 87:
            return True
        raise OSError(ctypes.get_last_error(), 'Cannot inspect owned analysis process')
    try:
        return kernel.WaitForSingleObject(handle, 0) == 0
    finally:
        kernel.CloseHandle(handle)


def finish(run, primary_pid, timeout_hours):
    run = Path(run)
    final = run / 'FINAL_EXTRACTION_STATUS.json'
    index = run / 'search-final.sqlite'
    if final.exists() or index.exists():
        raise FileExistsError('Final output already exists; preserve it')
    deadline = time.monotonic() + timeout_hours * 3600
    batch_path = run / 'native-batch-results.json'
    primary = run / 'native/FirefallClient-original/summary.json'
    print('Waiting for existing native jobs; no new game processes will be started', flush=True)
    while not (batch_path.exists() and (primary.exists() or process_exited(primary_pid))):
        if time.monotonic() >= deadline:
            report = dict(status='INCOMPLETE_TIMEOUT', all_game_information_recovered=False,
                          batch_finished=batch_path.exists(), primary_exported=primary.exists())
            final.write_text(json.dumps(report, indent=2), encoding='utf-8')
            return 2
        time.sleep(15)
    batch = json.loads(batch_path.read_text())
    coverage = snapshot(run)
    (run / 'coverage-final.json').write_text(json.dumps(coverage, indent=2), encoding='utf-8')
    index_coverage = build(run, index)
    connection = sqlite3.connect(f'{index.resolve().as_uri()}?mode=ro', uri=True)
    try:
        integrity = connection.execute('PRAGMA integrity_check').fetchall()
        missing_hashes = connection.execute("SELECT count(*) FROM documents WHERE length(sha256)!=64").fetchone()[0]
    finally:
        connection.close()
    problems = [record for record in batch if record['status'] != 'EXPORTED']
    complete = (not problems and not coverage['native_pending'] and not coverage['native_failures']
                and primary.exists() and integrity == [('ok',)] and missing_hashes == 0)
    report = dict(status='KNOWN_NATIVE_EXPORTS_COMPLETE' if complete else 'PARTIAL_WITH_EXPLICIT_GAPS',
                  all_game_information_recovered=False, original_native_source_recovered=False,
                  opaque_assets_fully_decoded=False, failed_jobs=problems,
                  primary_exported=primary.exists(), native_pending=coverage['native_pending'],
                  native_functions=coverage['native_functions'], native_failures=coverage['native_failures'],
                  sdb_rows=index_coverage['sdb_rows'], managed_source_files=index_coverage['managed_source_files'],
                  sqlite_integrity=integrity, missing_document_hashes=missing_hashes,
                  index=str(index), coverage=str(run / 'coverage-final.json'))
    final.write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2), flush=True)
    return 0 if complete else 1


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run')
    parser.add_argument('--primary-pid', type=int, required=True)
    parser.add_argument('--timeout-hours', type=float, default=24)
    args = parser.parse_args()
    raise SystemExit(finish(args.run, args.primary_pid, args.timeout_hours))

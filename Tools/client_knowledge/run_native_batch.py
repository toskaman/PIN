"""Decompile installed native dependencies, keeping each program in its own project."""
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
RUN = ROOT/'research/client_knowledge/prod-1962-20261011'
TOOLS = Path(r'D:\DevTools\PINReverseEngineering')
GHIDRA = TOOLS/'ghidra_12.1.4_PUBLIC_20260921/ghidra_12.1.4_PUBLIC/support/analyzeHeadless.bat'
JDK = TOOLS/'OpenJDK25U-jdk_x64_windows_hotspot_25.0.4.1_1/jdk-25.0.4.1+1'
CLIENT = Path(r'E:\SteamLibrary\steamapps\common\Firefall')

def run(record):
    name = Path(record['source']).name
    tag = name.replace('.', '_')+'-'+record['sha256'][:12]
    output = RUN/'native'/tag
    log = RUN/(tag+'.log')
    if output.exists() or log.exists():
        raise FileExistsError(f'preserve existing job: {tag}')
    env = dict(os.environ, JAVA_HOME=str(JDK))
    args = [str(GHIDRA), str(RUN/'ghidra-projects'), tag, '-import', str(CLIENT/record['source']),
            '-scriptPath', str(ROOT/'Tools/client_knowledge'), '-postScript', 'ExportClientKnowledge.java',
            str(output), '-max-cpu', '3']
    print('START '+record['source'], flush=True)
    with log.open('w', encoding='utf-8') as dest:
        result = subprocess.run(args, cwd=ROOT, env=env, stdout=dest, stderr=subprocess.STDOUT)
    summary = output/'summary.json'
    state = 'EXPORTED' if result.returncode == 0 and summary.exists() else 'FAILED'
    print(state+' '+record['source'], flush=True)
    return dict(record, status=state, exit_code=result.returncode, log=str(log), output=str(output))

if __name__ == '__main__':
    records = [json.loads(line) for line in (RUN/'corpus/manifest.jsonl').read_text().splitlines()]
    unique = {}
    exclusions = {'system/bin/FirefallProcess.exe', 'system/bin/FirefallClient.exe.pre_steam_patch'}
    for r in records:
        if r['source'].startswith('system/bin/') and r['status']=='PE_INDEXED_DECOMPILATION_PENDING' and r['source'] not in exclusions:
            unique.setdefault(r['sha256'], r)
    # Small dependencies first, then large libraries and the two remaining core variants.
    jobs = sorted(unique.values(), key=lambda r: ('FirefallClient' in r['source'], r['size']))
    plan = RUN/'native-batch-plan.json'
    if plan.exists():
        raise FileExistsError('existing batch plan; inspect status before resuming')
    plan.write_text(json.dumps(jobs, indent=2), encoding='utf-8')
    with ThreadPoolExecutor(max_workers=2) as pool:
        results = list(pool.map(run, jobs))
    (RUN/'native-batch-results.json').write_text(json.dumps(results, indent=2), encoding='utf-8')
    sys.exit(0 if all(r['status']=='EXPORTED' for r in results) else 1)

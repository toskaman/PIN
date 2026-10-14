"""Retry failed native functions in read-only projects, with explicit output validation."""
import json
import os
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[2]
RUN = ROOT / 'research/client_knowledge/prod-1962-20261011'
GHIDRA = Path(r'D:\DevTools\PINReverseEngineering\ghidra_12.1.4_PUBLIC_20260921\ghidra_12.1.4_PUBLIC\support\analyzeHeadless.bat')
JDK = Path(r'D:\DevTools\PINReverseEngineering\OpenJDK25U-jdk_x64_windows_hotspot_25.0.4.1_1\jdk-25.0.4.1+1')

if __name__ == '__main__':
    final = RUN / 'retry-batch-results-v2.json'
    if final.exists():
        raise FileExistsError('Preserve previous retry results')
    failures = json.loads((RUN/'native-failures-v1.json').read_text())
    results = []
    folders = sorted({row['folder'] for row in failures})
    for folder in folders:
        source = json.loads((RUN/'native'/folder/'summary.json').read_text())
        project = 'FirefallNative' if folder == 'FirefallClient-original' else folder
        output = RUN/'retry'/(folder+'-predicate-off')
        log = RUN/(folder+'-retry-predicate-off.log')
        if output.exists() or log.exists():
            raise FileExistsError(f'Preserve prior retry job: {folder}')
        environment = dict(os.environ,JAVA_HOME=str(JDK),GHIDRA_HEADLESS_MAXMEM='2G')
        args = [str(GHIDRA),str(RUN/'ghidra-projects'),project,'-process',source['program'],
                '-noanalysis','-readOnly','-scriptPath',str(ROOT/'Tools/client_knowledge'),
                '-postScript','RetryClientFunctions.java',str(output),str(RUN/(folder+'.retry-addresses.txt')),
                '180','predicate-off']
        print('START '+folder,flush=True)
        with log.open('x',encoding='utf-8') as stream:
            process = subprocess.run(args,cwd=ROOT,env=environment,stdout=stream,stderr=subprocess.STDOUT)
        summary_path = output/'summary.json'
        summary = json.loads(summary_path.read_text()) if summary_path.exists() else None
        valid = summary is not None and summary['sha256'] == source['sha256'] and summary['attempted'] == source['failed']
        result = dict(folder=folder,exit_code=process.returncode,summary=summary,status='EXPORTED' if valid else 'FAILED',log=str(log))
        results.append(result)
        print(result['status']+' '+folder,flush=True)
    final.write_text(json.dumps(results,indent=2),encoding='utf-8')
    raise SystemExit(0 if all(row['status']=='EXPORTED' for row in results) else 1)

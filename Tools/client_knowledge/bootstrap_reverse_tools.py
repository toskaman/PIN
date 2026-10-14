"""Install verified portable reverse engineering tools without changing PATH or the game."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import urllib.request
import zipfile

ROOT = Path(r'D:\DevTools\PINReverseEngineering')

def fetch(url):
    return urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'PIN-local-research'}), timeout=60)

def install(spec):
    name, url, expected = spec
    archive = ROOT / name
    if not archive.exists():
        partial = archive.with_suffix('.part')
        total = 0
        with fetch(url) as source, partial.open('wb') as dest:
            while chunk := source.read(1024 * 1024):
                dest.write(chunk)
                total += len(chunk)
                if total % (32 * 1024 * 1024) == 0:
                    print(f'{name}: {total // (1024*1024)} MiB downloaded', flush=True)
        partial.rename(archive)
    with archive.open('rb') as stream:
        digest = hashlib.file_digest(stream, 'sha256').hexdigest()
    if digest.lower() != expected.lower():
        raise ValueError(f'checksum mismatch: {name}')
    destination = ROOT / archive.stem
    if not destination.exists():
        with zipfile.ZipFile(archive) as z:
            for info in z.infolist():
                candidate = (destination / info.filename).resolve()
                if not candidate.is_relative_to(destination.resolve()):
                    raise ValueError('unsafe archive member')
                if (info.external_attr >> 16) & 0o170000 == 0o120000:
                    raise ValueError('symlink archive member')
            destination.mkdir()
            z.extractall(destination)
    print(f'VERIFIED {name}: {digest}', flush=True)
    return {'archive': str(archive), 'source': url, 'sha256': digest, 'directory': str(destination)}

def main():
    ROOT.mkdir(parents=True, exist_ok=True)
    ghidra = json.load(fetch('https://api.github.com/repos/NationalSecurityAgency/ghidra/releases/latest'))
    asset = next(a for a in ghidra['assets'] if a['name'].endswith('.zip'))
    if not asset.get('digest', '').startswith('sha256:'):
        raise ValueError('missing official Ghidra SHA256')
    java = json.load(fetch('https://api.github.com/repos/adoptium/temurin25-binaries/releases/latest'))
    jdk = next(a for a in java['assets'] if 'jdk_x64_windows_hotspot' in a['name'] and a['name'].endswith('.zip'))
    checksum_asset = next(a for a in java['assets'] if a['name'] == jdk['name'] + '.sha256.txt')
    checksum = fetch(checksum_asset['browser_download_url']).read().decode().split()[0]
    specs = [(asset['name'], asset['browser_download_url'], asset['digest'].split(':')[1]),
             (jdk['name'], jdk['browser_download_url'], checksum)]
    with ThreadPoolExecutor(max_workers=2) as pool:
        results = list(pool.map(install, specs))
    manifest = ROOT / 'verified-tools.json'
    if manifest.exists():
        raise FileExistsError('keep previous tool provenance; choose a new bootstrap location')
    manifest.write_text(json.dumps(results, indent=2), encoding='utf-8')

if __name__ == '__main__':
    main()

"""Back up only existing Shared.Udp release artifacts before rebuilding."""

from datetime import datetime, timedelta
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[2]
BACKUPS = Path("D:/DevBackups/PIN")
TARGETS = [
    ROOT / directory / filename
    for directory in (
        "Lib/Shared.Udp/bin/Release/net9.0",
        "UdpHosts/MatrixServer/bin/Release/net9.0",
        "UdpHosts/GameServer/bin/Release/net9.0",
    )
    for filename in ("Shared.Udp.dll", "Shared.Udp.pdb")
]


def main() -> None:
    BACKUPS.mkdir(parents=True, exist_ok=True)
    existing = [path for path in TARGETS if path.is_file()]
    if not existing:
        raise SystemExit("No existing release artifacts to back up")
    archive = BACKUPS / f"PIN_{datetime.now():%Y-%m-%d_%H-%M-%S}.zip"
    with ZipFile(archive, "w", ZIP_DEFLATED) as bundle:
        for path in existing:
            bundle.write(path, path.relative_to(ROOT).as_posix())
    cutoff = datetime.now() - timedelta(days=90)
    for old in BACKUPS.glob("PIN_*.zip"):
        if old != archive and datetime.fromtimestamp(old.stat().st_mtime) < cutoff:
            old.unlink()
    print(f"ARCHIVE={archive}")
    for path in existing:
        print(f"FILE={path}")


if __name__ == "__main__":
    main()

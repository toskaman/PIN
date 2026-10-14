"""Back up only existing runtime files touched by a physical client run."""

from datetime import datetime, timedelta
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[2]
BACKUPS = Path("D:/DevBackups/PIN")
CLIENT_LOG = Path.home() / "AppData/Local/Red 5 Studios/Firefall/console.log"
TARGETS = [
    ROOT / "ServerData/characters.json",
    ROOT / "ServerData/exchange.sqlite",
    ROOT / "ServerData/market.sqlite",
    ROOT / "ServerData/nanoprinter_response.json",
    ROOT / "logs/master_20260926.log",
    ROOT / "logs/matrix_20260926.log",
    CLIENT_LOG,
]


def main() -> None:
    BACKUPS.mkdir(parents=True, exist_ok=True)
    existing = [path for path in TARGETS if path.is_file()]
    if not existing:
        raise SystemExit("No targeted existing files to back up")
    archive = BACKUPS / f"PIN_{datetime.now():%Y-%m-%d_%H-%M-%S}.zip"
    with ZipFile(archive, "w", ZIP_DEFLATED) as bundle:
        for path in existing:
            name = path.relative_to(ROOT).as_posix() if path.is_relative_to(ROOT) else "client/console.log"
            bundle.write(path, name)
    cutoff = datetime.now() - timedelta(days=90)
    for old in BACKUPS.glob("PIN_*.zip"):
        if old != archive and datetime.fromtimestamp(old.stat().st_mtime) < cutoff:
            old.unlink()
    print(f"ARCHIVE={archive}")
    for path in existing:
        print(f"FILE={path}")


if __name__ == "__main__":
    main()

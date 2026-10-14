"""Delta backup of existing files that client-free test generators can overwrite."""

from datetime import datetime, timedelta
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[2]
BACKUPS = Path("D:/DevBackups/PIN")
GENERATED_DIRS = (
    "research/audit/census",
    "research/audit/context",
    "research/audit/graphs",
    "UdpHosts/GameServer/StaticDB/CustomData/Reconstructed",
)
GENERATED_FILES = (
    "_scratch/audit/_effect_graphs.txt",
    "_scratch/audit/_id_probe.txt",
    "_scratch/audit/_level_sync.txt",
    "_scratch/audit/_ref_probe.txt",
    "_scratch/captures/2016-11-15.messages.log",
    "_scratch/captures/unlocks_raw.hex",
    "THUMPER_BEACONS_SDB.md",
    "MONSTER_CATALOGUE_SDB.md",
    "THUMPER_SPAWN_MATRIX.md",
    "CHAT_COMMAND_MATRIX.md",
    "CALLDOWN_MATRIX.md",
    "ZONE_RESEARCH_MATRIX.md",
    "BATTLEFRAME_COMPATIBILITY_MATRIX.md",
    "ABILITY_COMPATIBILITY_MATRIX.md",
    "MISSION_COMPATIBILITY_MATRIX.md",
    "GAME_COMPATIBILITY_MATRIX.md",
    "research/SDB_RESOURCE_NODE_TYPES.md",
    "research/ALL_MISSION_REWARDS_SDB.md",
    "research/MASTER_MISSION_CATALOGUE.md",
    "research/CLASSIC_VARIANT_ROOTITEM_IDENTITY_CHECK.md",
    "research/REAL_CLIENT_CRAFTING_DUMP.md",
    "Lib/Shared.Common/ClassicCrafting/Data/nanoprints.json",
    "Docs/BENCHMARK_PRE_OPTIMIZATION.md",
    "UdpHosts/GameServer/StaticDB/CustomData/chunk_origins.json",
    "ServerData/abuse_reports.jsonl",
)


def main() -> None:
    targets = {ROOT / name for name in GENERATED_FILES}
    for directory in GENERATED_DIRS:
        targets.update((ROOT / directory).rglob("*"))
    targets.update(path for path in (ROOT / "research/audit").glob("*")
                   if path.is_file() and path.name != "AUDIT_REPORT.md")
    targets.update(path for path in (ROOT / "research/captures/2016-11-15").glob("*")
                   if path.is_file() and path.name != "login_unlocks_by_frame.txt")
    existing = sorted(path for path in targets if path.is_file())
    BACKUPS.mkdir(parents=True, exist_ok=True)
    archive = BACKUPS / f"PIN_{datetime.now():%Y-%m-%d_%H-%M-%S}.zip"
    with ZipFile(archive, "w", ZIP_DEFLATED) as bundle:
        for path in existing:
            bundle.write(path, path.relative_to(ROOT).as_posix())
    cutoff = datetime.now() - timedelta(days=90)
    for old in BACKUPS.glob("PIN_*.zip"):
        if old != archive and datetime.fromtimestamp(old.stat().st_mtime) < cutoff:
            old.unlink()
    print(f"ARCHIVE={archive}")
    print(f"COUNT={len(existing)}")
    for path in existing:
        print(f"FILE={path.relative_to(ROOT).as_posix()}")


if __name__ == "__main__":
    main()
